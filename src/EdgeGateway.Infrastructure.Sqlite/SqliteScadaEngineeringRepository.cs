using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using Microsoft.Data.Sqlite;

namespace EdgeGateway.Infrastructure.Sqlite;

/// <summary>
/// Transactional C6 engineering store. Draft and published payloads never share a
/// mutable row. Package export includes both screen and template revision provenance;
/// deployment consumers can therefore resolve the exact Published content without
/// accidentally promoting an unpublished draft.
/// </summary>
public sealed class SqliteScadaEngineeringRepository(ISqliteConnectionFactory db) : IScadaEngineeringRepository
{
    private static string Now() => DateTimeOffset.UtcNow.ToString("O");
    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    public async Task<List<ScadaScreen>> GetScreensAsync(CancellationToken ct = default)
    {
        using var c = db.CreateConnection();
        c.Open();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT id,name,description,type,canvas_width,canvas_height,lifecycle,draft_revision,published_revision,created_at,updated_at,published_at,published_by,metadata_json FROM scada_screens ORDER BY name";
        using var r = await q.ExecuteReaderAsync(ct);
        var result = new List<ScadaScreen>();
        while (await r.ReadAsync(ct)) result.Add(Screen(r));
        return result;
    }

    public async Task<ScadaScreen?> GetScreenAsync(string id, CancellationToken ct = default) =>
        (await GetScreensAsync(ct)).FirstOrDefault(x => x.Id == id);

    public Task<ScadaScreenRevision?> GetDraftAsync(string id, CancellationToken ct = default) =>
        GetRevisionAsync(id, null, false, ct);

    public async Task<ScadaScreenRevision?> GetPublishedAsync(string id, CancellationToken ct = default)
    {
        var revision = await GetRevisionAsync(id, null, true, ct);
        if (revision is not null) revision.DocumentJson = await ResolveBindings(revision.DocumentJson, ct);
        return revision;
    }

    private async Task<ScadaScreenRevision?> GetRevisionAsync(
        string id,
        int? revision,
        bool published,
        CancellationToken ct)
    {
        using var c = db.CreateConnection();
        c.Open();
        using var q = c.CreateCommand();
        q.CommandText = published
            ? "SELECT r.screen_id,r.revision,r.lifecycle,r.document_json,r.fingerprint,r.changed_by,r.change_summary,r.changed_at,r.previous_published_revision FROM scada_screen_revisions r JOIN scada_screens s ON s.id=r.screen_id AND s.published_revision=r.revision WHERE r.screen_id=@id"
            : "SELECT screen_id,revision,lifecycle,document_json,fingerprint,changed_by,change_summary,changed_at,previous_published_revision FROM scada_screen_revisions WHERE screen_id=@id " +
              (revision.HasValue ? "AND revision=@rev" : "ORDER BY revision DESC LIMIT 1");
        q.Parameters.AddWithValue("@id", id);
        if (revision.HasValue) q.Parameters.AddWithValue("@rev", revision.Value);
        using var r = await q.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Revision(r) : null;
    }

    public async Task<List<ScadaScreenRevision>> GetRevisionsAsync(string id, CancellationToken ct = default)
    {
        using var c = db.CreateConnection();
        c.Open();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT screen_id,revision,lifecycle,document_json,fingerprint,changed_by,change_summary,changed_at,previous_published_revision FROM scada_screen_revisions WHERE screen_id=@id ORDER BY revision DESC";
        q.Parameters.AddWithValue("@id", id);
        using var r = await q.ExecuteReaderAsync(ct);
        var result = new List<ScadaScreenRevision>();
        while (await r.ReadAsync(ct)) result.Add(Revision(r));
        return result;
    }

    public async Task<ScadaScreen> SaveDraftAsync(
        ScadaScreen screen,
        string document,
        string actor,
        string summary,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(screen.Id)) screen.Id = Guid.NewGuid().ToString("N");
        if (document.Length > 2_000_000) throw new InvalidOperationException("Screen document exceeds 2 MiB.");

        using var c = db.CreateConnection();
        c.Open();
        using var tx = c.BeginTransaction();
        var existing = await Scalar(c, tx, "SELECT draft_revision FROM scada_screens WHERE id=@id", screen.Id, ct);
        var revision = existing is null ? 1 : Convert.ToInt32(existing) + 1;
        var now = Now();

        using (var q = c.CreateCommand())
        {
            q.Transaction = tx;
            q.CommandText = "INSERT INTO scada_screens(id,name,description,type,canvas_width,canvas_height,lifecycle,draft_revision,published_revision,created_at,updated_at,published_at,published_by,metadata_json) VALUES(@id,@n,@d,@t,@w,@h,'Draft',@r,NULL,@now,@now,NULL,NULL,@m) ON CONFLICT(id) DO UPDATE SET name=@n,description=@d,type=@t,canvas_width=@w,canvas_height=@h,lifecycle='Draft',draft_revision=@r,updated_at=@now,metadata_json=@m";
            q.Parameters.AddWithValue("@id", screen.Id);
            q.Parameters.AddWithValue("@n", screen.Name.Trim());
            q.Parameters.AddWithValue("@d", screen.Description);
            q.Parameters.AddWithValue("@t", screen.Type);
            q.Parameters.AddWithValue("@w", screen.CanvasWidth);
            q.Parameters.AddWithValue("@h", screen.CanvasHeight);
            q.Parameters.AddWithValue("@r", revision);
            q.Parameters.AddWithValue("@now", now);
            q.Parameters.AddWithValue("@m", screen.MetadataJson);
            await q.ExecuteNonQueryAsync(ct);
        }

        await InsertRevision(c, tx, screen.Id, revision, ScadaLifecycle.Draft, document, actor, summary, null, ct);
        tx.Commit();
        return (await GetScreenAsync(screen.Id, ct))!;
    }

    public async Task<ScadaValidationResult> ValidateAsync(string id, CancellationToken ct = default)
    {
        var screen = await GetScreenAsync(id, ct) ?? throw new KeyNotFoundException();
        var draft = await GetDraftAsync(id, ct) ?? throw new KeyNotFoundException();
        var result = new ScadaValidationResult { CandidateRevision = draft.Revision };

        if (string.IsNullOrWhiteSpace(screen.Name))
            Issue(result, "screen.name", "Screen name is required", id);
        if (screen.CanvasWidth < 320 || screen.CanvasWidth > 7680 || screen.CanvasHeight < 240 || screen.CanvasHeight > 4320)
            Issue(result, "screen.geometry", "Canvas resolution is outside supported bounds", id);

        try
        {
            using var doc = JsonDocument.Parse(draft.DocumentJson, new JsonDocumentOptions { MaxDepth = 32 });
            var ids = new HashSet<string>();
            if (doc.RootElement.TryGetProperty("widgets", out var widgets) && widgets.ValueKind == JsonValueKind.Array)
            {
                foreach (var widget in widgets.EnumerateArray())
                {
                    var widgetId = widget.TryGetProperty("id", out var idProperty) ? idProperty.GetString() : null;
                    if (string.IsNullOrWhiteSpace(widgetId) || !ids.Add(widgetId))
                        Issue(result, "widget.id", "Widget IDs must be present and unique", widgetId);

                    foreach (var geometryName in new[] { "x", "y", "w", "h" })
                    {
                        if (!widget.TryGetProperty(geometryName, out var geometry)
                            || !geometry.TryGetDouble(out var value)
                            || !double.IsFinite(value)
                            || (geometryName is "w" or "h") && value <= 0)
                            Issue(result, "widget.geometry", $"Invalid {geometryName}", widgetId);
                    }

                    if (widget.TryGetProperty("svg", out var svg) && Unsafe(svg.GetString()))
                        Issue(result, "widget.svg", "Unsafe SVG content", widgetId);
                    if (widget.TryGetProperty("navigationUrl", out var navigation) && UnsafeUrl(navigation.GetString()))
                        Issue(result, "widget.navigation", "Unsafe navigation URL", widgetId);

                    if (widget.TryGetProperty("binding", out var binding))
                    {
                        if (binding.TryGetProperty("tagId", out var tagId)
                            && !string.IsNullOrWhiteSpace(tagId.GetString())
                            && !await Exists(ct, "SELECT 1 FROM Tags WHERE TagId=@v", tagId.GetString()!))
                            Issue(result, "binding.tag", "Tag binding does not resolve", widgetId);

                        if (binding.TryGetProperty("assetId", out var assetId)
                            && binding.TryGetProperty("semanticRole", out var role)
                            && !await ExistsPair(ct, assetId.GetString(), role.GetString()))
                            Issue(result, "binding.semantic", "Asset/SemanticRole binding does not resolve", widgetId);
                    }
                }
            }
        }
        catch (JsonException)
        {
            Issue(result, "document.json", "Malformed or excessively deep document", id);
        }

        if (result.IsValid)
        {
            using var c = db.CreateConnection();
            c.Open();
            using var q = c.CreateCommand();
            q.CommandText = "UPDATE scada_screen_revisions SET lifecycle='Validated' WHERE screen_id=@id AND revision=@r; UPDATE scada_screens SET lifecycle='Validated' WHERE id=@id";
            q.Parameters.AddWithValue("@id", id);
            q.Parameters.AddWithValue("@r", draft.Revision);
            await q.ExecuteNonQueryAsync(ct);
        }

        return result;
    }

    public async Task<ScadaScreenRevision> PublishAsync(
        string id,
        string actor,
        string summary,
        CancellationToken ct = default)
    {
        var valid = await ValidateAsync(id, ct);
        if (!valid.IsValid) throw new InvalidOperationException("Validation errors block publish.");

        using var c = db.CreateConnection();
        c.Open();
        using var tx = c.BeginTransaction();
        var previous = await Scalar(c, tx, "SELECT published_revision FROM scada_screens WHERE id=@id", id, ct);
        using var q = c.CreateCommand();
        q.Transaction = tx;
        q.CommandText = "UPDATE scada_screen_revisions SET lifecycle='Published',previous_published_revision=@p,change_summary=@s WHERE screen_id=@id AND revision=@r; UPDATE scada_screens SET lifecycle='Published',published_revision=@r,published_at=@now,published_by=@a WHERE id=@id";
        q.Parameters.AddWithValue("@id", id);
        q.Parameters.AddWithValue("@r", valid.CandidateRevision);
        q.Parameters.AddWithValue("@p", previous ?? DBNull.Value);
        q.Parameters.AddWithValue("@s", summary);
        q.Parameters.AddWithValue("@now", Now());
        q.Parameters.AddWithValue("@a", actor);
        await q.ExecuteNonQueryAsync(ct);
        tx.Commit();
        return (await GetPublishedAsync(id, ct))!;
    }

    public async Task<ScadaScreenRevision> RollbackAsync(
        string id,
        int revision,
        string actor,
        CancellationToken ct = default)
    {
        var old = await GetRevisionAsync(id, revision, false, ct) ?? throw new KeyNotFoundException();
        var screen = await GetScreenAsync(id, ct) ?? throw new KeyNotFoundException();
        await SaveDraftAsync(screen, old.DocumentJson, actor, $"Rollback from revision {revision}", ct);
        return await PublishAsync(id, actor, $"Rollback published from revision {revision}", ct);
    }

    public async Task<List<ScadaTemplate>> GetTemplatesAsync(string? kind = null, CancellationToken ct = default)
    {
        using var c = db.CreateConnection();
        c.Open();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT id,name,kind,draft_revision,published_revision,document_json,updated_at FROM scada_templates" +
            (kind is null ? "" : " WHERE kind=@k") + " ORDER BY name";
        if (kind is not null) q.Parameters.AddWithValue("@k", kind);
        using var r = await q.ExecuteReaderAsync(ct);
        var result = new List<ScadaTemplate>();
        while (await r.ReadAsync(ct))
        {
            result.Add(new ScadaTemplate
            {
                Id = r.GetString(0),
                Name = r.GetString(1),
                Kind = r.GetString(2),
                DraftRevision = r.GetInt32(3),
                PublishedRevision = r.IsDBNull(4) ? null : r.GetInt32(4),
                DocumentJson = r.GetString(5),
                UpdatedAt = DateTimeOffset.Parse(r.GetString(6)),
            });
        }
        return result;
    }

    /// <summary>
    /// Concrete deployment/export helper. Kept off IScadaEngineeringRepository to avoid
    /// expanding the public application contract purely for package provenance.
    /// </summary>
    public async Task<List<ScadaTemplateRevision>> GetTemplateRevisionsAsync(
        string id,
        CancellationToken ct = default)
    {
        using var c = db.CreateConnection();
        c.Open();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT template_id,revision,kind,document_json,fingerprint,changed_by,changed_at FROM scada_template_revisions WHERE template_id=@id ORDER BY revision DESC";
        q.Parameters.AddWithValue("@id", id);
        using var r = await q.ExecuteReaderAsync(ct);
        var result = new List<ScadaTemplateRevision>();
        while (await r.ReadAsync(ct))
        {
            result.Add(new ScadaTemplateRevision
            {
                TemplateId = r.GetString(0),
                Revision = r.GetInt32(1),
                Kind = r.GetString(2),
                DocumentJson = r.GetString(3),
                Fingerprint = r.GetString(4),
                ChangedBy = r.GetString(5),
                ChangedAt = DateTimeOffset.Parse(r.GetString(6)),
            });
        }
        return result;
    }

    public async Task<ScadaTemplate> SaveTemplateAsync(
        ScadaTemplate template,
        string actor,
        CancellationToken ct = default)
    {
        if (template.Kind is not (ScadaTemplateKinds.Symbol or ScadaTemplateKinds.Faceplate))
            throw new InvalidOperationException("Unsupported template kind");
        if (string.IsNullOrWhiteSpace(template.Id)) template.Id = Guid.NewGuid().ToString("N");

        using var c = db.CreateConnection();
        c.Open();
        using var tx = c.BeginTransaction();
        var old = await Scalar(c, tx, "SELECT draft_revision FROM scada_templates WHERE id=@id", template.Id, ct);
        template.DraftRevision = old is null ? 1 : Convert.ToInt32(old) + 1;
        template.UpdatedAt = DateTimeOffset.UtcNow;

        using (var q = c.CreateCommand())
        {
            q.Transaction = tx;
            q.CommandText = "INSERT INTO scada_templates VALUES(@id,@n,@k,@r,NULL,@d,@now) ON CONFLICT(id) DO UPDATE SET name=@n,kind=@k,draft_revision=@r,document_json=@d,updated_at=@now";
            q.Parameters.AddWithValue("@id", template.Id);
            q.Parameters.AddWithValue("@n", template.Name);
            q.Parameters.AddWithValue("@k", template.Kind);
            q.Parameters.AddWithValue("@r", template.DraftRevision);
            q.Parameters.AddWithValue("@d", template.DocumentJson);
            q.Parameters.AddWithValue("@now", template.UpdatedAt.ToString("O"));
            await q.ExecuteNonQueryAsync(ct);
        }

        using (var q = c.CreateCommand())
        {
            q.Transaction = tx;
            q.CommandText = "INSERT INTO scada_template_revisions VALUES(@id,@r,@k,@d,@f,@a,@now)";
            q.Parameters.AddWithValue("@id", template.Id);
            q.Parameters.AddWithValue("@r", template.DraftRevision);
            q.Parameters.AddWithValue("@k", template.Kind);
            q.Parameters.AddWithValue("@d", template.DocumentJson);
            q.Parameters.AddWithValue("@f", Hash(template.DocumentJson));
            q.Parameters.AddWithValue("@a", actor);
            q.Parameters.AddWithValue("@now", template.UpdatedAt.ToString("O"));
            await q.ExecuteNonQueryAsync(ct);
        }

        tx.Commit();
        return template;
    }

    public async Task<ScadaTemplateRevision> PublishTemplateAsync(
        string id,
        string actor,
        CancellationToken ct = default)
    {
        using var c = db.CreateConnection();
        c.Open();
        using var q = c.CreateCommand();
        q.CommandText = "UPDATE scada_templates SET published_revision=draft_revision WHERE id=@id; SELECT t.id,t.draft_revision,t.kind,t.document_json,r.fingerprint,@a,t.updated_at FROM scada_templates t JOIN scada_template_revisions r ON r.template_id=t.id AND r.revision=t.draft_revision WHERE t.id=@id";
        q.Parameters.AddWithValue("@id", id);
        q.Parameters.AddWithValue("@a", actor);
        using var r = await q.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) throw new KeyNotFoundException();
        return new ScadaTemplateRevision
        {
            TemplateId = r.GetString(0),
            Revision = r.GetInt32(1),
            Kind = r.GetString(2),
            DocumentJson = r.GetString(3),
            Fingerprint = r.GetString(4),
            ChangedBy = r.GetString(5),
            ChangedAt = DateTimeOffset.Parse(r.GetString(6)),
        };
    }

    public async Task<ScadaPackage> ExportAsync(CancellationToken ct = default)
    {
        var screens = await GetScreensAsync(ct);
        var revisions = new List<ScadaScreenRevision>();
        foreach (var screen in screens)
            revisions.AddRange(await GetRevisionsAsync(screen.Id, ct));

        var templates = await GetTemplatesAsync(null, ct);
        var templateRevisions = new List<ScadaTemplateRevision>();
        foreach (var template in templates)
            templateRevisions.AddRange(await GetTemplateRevisionsAsync(template.Id, ct));

        return new ScadaPackage
        {
            ExportedAt = DateTimeOffset.UtcNow,
            Screens = screens,
            Revisions = revisions,
            Templates = templates,
            TemplateRevisions = templateRevisions,
        };
    }

    public async Task<ScadaValidationResult> ImportAsync(
        ScadaPackage package,
        bool dryRun,
        CancellationToken ct = default)
    {
        var result = new ScadaValidationResult();
        if (package.Format != "EdgeGateway.Scada" || package.FormatVersion != 1 || package.SchemaCompatibility != "C6")
            Issue(result, "package.compatibility", "Unsupported SCADA package", null);
        if (package.Screens.GroupBy(x => x.Id).Any(x => x.Count() > 1))
            Issue(result, "package.ids", "Package has colliding screen IDs", null);
        if (package.Templates.GroupBy(x => x.Id).Any(x => x.Count() > 1))
            Issue(result, "package.templateIds", "Package has colliding template IDs", null);

        foreach (var screen in package.Screens.Where(x => x.PublishedRevision.HasValue))
        {
            if (!package.Revisions.Any(x => x.ScreenId == screen.Id && x.Revision == screen.PublishedRevision))
                Issue(result, "package.publishedRevision", $"Published revision for screen {screen.Id} is missing", screen.Id);
        }

        foreach (var template in package.Templates.Where(x => x.PublishedRevision.HasValue))
        {
            var hasRevision = package.TemplateRevisions.Any(x =>
                x.TemplateId == template.Id && x.Revision == template.PublishedRevision);
            var currentDocumentIsPublished = template.PublishedRevision == template.DraftRevision;
            if (!hasRevision && !currentDocumentIsPublished)
                Issue(result, "package.publishedTemplateRevision", $"Published revision for template {template.Id} is missing", template.Id);
        }

        if (!dryRun && result.IsValid)
        {
            foreach (var screen in package.Screens)
            {
                if (await GetScreenAsync(screen.Id, ct) is not null)
                {
                    Issue(result, "package.conflict", $"Screen {screen.Id} already exists", screen.Id);
                    continue;
                }
                var revision = package.Revisions
                    .Where(x => x.ScreenId == screen.Id)
                    .OrderByDescending(x => x.Revision)
                    .FirstOrDefault();
                await SaveDraftAsync(screen, revision?.DocumentJson ?? "{\"widgets\":[]}", "import", "Package import", ct);
            }
        }

        return result;
    }

    private async Task<bool> Exists(CancellationToken ct, string sql, string value)
    {
        using var c = db.CreateConnection();
        c.Open();
        using var q = c.CreateCommand();
        q.CommandText = sql;
        q.Parameters.AddWithValue("@v", value);
        return await q.ExecuteScalarAsync(ct) is not null;
    }

    private async Task<string> ResolveBindings(string json, CancellationToken ct)
    {
        var root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { MaxDepth = 32 });
        if (root?["widgets"] is not JsonArray widgets) return json;
        using var c = db.CreateConnection();
        c.Open();
        foreach (var widget in widgets)
        {
            if (widget?["binding"] is not JsonObject binding) continue;
            var asset = binding["assetId"]?.GetValue<string>();
            var role = binding["semanticRole"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(asset) || string.IsNullOrWhiteSpace(role)) continue;
            using var q = c.CreateCommand();
            q.CommandText = "SELECT TagId FROM Tags WHERE AssetId=@a AND SemanticRole=@r AND Enabled=1 ORDER BY Id LIMIT 1";
            q.Parameters.AddWithValue("@a", asset);
            q.Parameters.AddWithValue("@r", role);
            binding["resolvedTagId"] = (await q.ExecuteScalarAsync(ct))?.ToString();
        }
        return root.ToJsonString();
    }

    private async Task<bool> ExistsPair(CancellationToken ct, string? asset, string? role)
    {
        if (string.IsNullOrWhiteSpace(asset) || string.IsNullOrWhiteSpace(role)) return false;
        using var c = db.CreateConnection();
        c.Open();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT 1 FROM Tags WHERE AssetId=@a AND SemanticRole=@r LIMIT 1";
        q.Parameters.AddWithValue("@a", asset);
        q.Parameters.AddWithValue("@r", role);
        return await q.ExecuteScalarAsync(ct) is not null;
    }

    private static bool Unsafe(string? value) =>
        value is not null && (
            value.Contains("<script", StringComparison.OrdinalIgnoreCase)
            || value.Contains("onload=", StringComparison.OrdinalIgnoreCase)
            || value.Contains("javascript:", StringComparison.OrdinalIgnoreCase));

    private static bool UnsafeUrl(string? value) =>
        value is not null
        && !(value.StartsWith("/", StringComparison.Ordinal)
             || value.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

    private static void Issue(ScadaValidationResult result, string code, string message, string? id) =>
        result.Issues.Add(new ScadaValidationIssue { Code = code, Message = message, ObjectId = id });

    private static async Task<object?> Scalar(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string sql,
        string id,
        CancellationToken ct)
    {
        using var q = connection.CreateCommand();
        q.Transaction = transaction;
        q.CommandText = sql;
        q.Parameters.AddWithValue("@id", id);
        return await q.ExecuteScalarAsync(ct);
    }

    private static async Task InsertRevision(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string id,
        int revision,
        string lifecycle,
        string document,
        string actor,
        string summary,
        int? previous,
        CancellationToken ct)
    {
        using var q = connection.CreateCommand();
        q.Transaction = transaction;
        q.CommandText = "INSERT INTO scada_screen_revisions VALUES(@id,@r,@l,@d,@f,@a,@s,@now,@p)";
        q.Parameters.AddWithValue("@id", id);
        q.Parameters.AddWithValue("@r", revision);
        q.Parameters.AddWithValue("@l", lifecycle);
        q.Parameters.AddWithValue("@d", document);
        q.Parameters.AddWithValue("@f", Hash(document));
        q.Parameters.AddWithValue("@a", actor);
        q.Parameters.AddWithValue("@s", summary);
        q.Parameters.AddWithValue("@now", Now());
        q.Parameters.AddWithValue("@p", previous ?? (object)DBNull.Value);
        await q.ExecuteNonQueryAsync(ct);
    }

    private static ScadaScreen Screen(SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        Name = r.GetString(1),
        Description = r.GetString(2),
        Type = r.GetString(3),
        CanvasWidth = r.GetInt32(4),
        CanvasHeight = r.GetInt32(5),
        Lifecycle = r.GetString(6),
        DraftRevision = r.GetInt32(7),
        PublishedRevision = r.IsDBNull(8) ? null : r.GetInt32(8),
        CreatedAt = DateTimeOffset.Parse(r.GetString(9)),
        UpdatedAt = DateTimeOffset.Parse(r.GetString(10)),
        PublishedAt = r.IsDBNull(11) ? null : DateTimeOffset.Parse(r.GetString(11)),
        PublishedBy = r.IsDBNull(12) ? null : r.GetString(12),
        MetadataJson = r.GetString(13),
    };

    private static ScadaScreenRevision Revision(SqliteDataReader r) => new()
    {
        ScreenId = r.GetString(0),
        Revision = r.GetInt32(1),
        Lifecycle = r.GetString(2),
        DocumentJson = r.GetString(3),
        Fingerprint = r.GetString(4),
        ChangedBy = r.GetString(5),
        ChangeSummary = r.GetString(6),
        ChangedAt = DateTimeOffset.Parse(r.GetString(7)),
        PreviousPublishedRevision = r.IsDBNull(8) ? null : r.GetInt32(8),
    };
}
