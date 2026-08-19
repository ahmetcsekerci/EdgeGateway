using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EdgeGateway.Core.Models;
using EdgeGateway.Infrastructure.Sqlite;

namespace EdgeGateway.Host.Deployment;

/// <summary>
/// Applies the Published intent of a signed SCADA package to a target candidate while
/// preserving the target gateway's own revision history. Source revision numbers,
/// authors and timestamps are provenance only and are never copied as local history.
/// </summary>
internal static class ScadaConfigurationDeployment
{
    public static void EnsureNonDestructive(
        ISqliteConnectionFactory factory,
        ScadaPackage target)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(target);
        ValidatePackageShape(target);

        var repository = new SqliteScadaEngineeringRepository(factory);
        var current = repository.ExportAsync().GetAwaiter().GetResult();
        var currentScreens = current.Screens
            .Where(x => x.PublishedRevision.HasValue)
            .Select(x => x.Id)
            .ToHashSet(StringComparer.Ordinal);
        var targetScreens = target.Screens
            .Where(x => x.PublishedRevision.HasValue)
            .Select(x => x.Id)
            .ToHashSet(StringComparer.Ordinal);
        var removedScreens = currentScreens.Except(targetScreens, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

        var currentTemplates = current.Templates
            .Where(x => x.PublishedRevision.HasValue)
            .Select(x => x.Id)
            .ToHashSet(StringComparer.Ordinal);
        var targetTemplates = target.Templates
            .Where(x => x.PublishedRevision.HasValue)
            .Select(x => x.Id)
            .ToHashSet(StringComparer.Ordinal);
        var removedTemplates = currentTemplates.Except(targetTemplates, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

        if (removedScreens.Count > 0 || removedTemplates.Count > 0)
        {
            var detail = new List<string>();
            if (removedScreens.Count > 0) detail.Add("screens: " + string.Join(", ", removedScreens));
            if (removedTemplates.Count > 0) detail.Add("templates: " + string.Join(", ", removedTemplates));
            throw new InvalidOperationException(
                "Signed SCADA deployment would remove Published engineering identities without retirement semantics (" +
                string.Join("; ", detail) + ").");
        }
    }

    public static void ApplyPublished(
        ISqliteConnectionFactory factory,
        ScadaPackage target,
        string actor,
        string summary)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(target);
        if (string.IsNullOrWhiteSpace(actor)) actor = "configuration-deployment";
        if (string.IsNullOrWhiteSpace(summary)) summary = "Signed configuration deployment";

        ValidatePackageShape(target);
        // R4 owns removals. At this stage target identities that remain active are
        // recreated through the local revision lifecycle; omitted Published identities
        // are retired after desired content is applied.
        var repository = new SqliteScadaEngineeringRepository(factory);
        var packageValidation = repository.ImportAsync(target, dryRun: true).GetAwaiter().GetResult();
        ThrowIfInvalid(packageValidation, "SCADA package preflight");

        foreach (var targetScreen in target.Screens
                     .Where(x => x.PublishedRevision.HasValue)
                     .OrderBy(x => x.Id, StringComparer.Ordinal))
        {
            var desiredRevision = target.Revisions.First(x =>
                x.ScreenId == targetScreen.Id && x.Revision == targetScreen.PublishedRevision!.Value);
            var existing = repository.GetScreenAsync(targetScreen.Id).GetAwaiter().GetResult();
            var existingPublished = existing?.PublishedRevision is int existingRevision
                ? repository.GetRevisionsAsync(targetScreen.Id).GetAwaiter().GetResult()
                    .FirstOrDefault(x => x.Revision == existingRevision)
                : null;

            if (ScreenSemanticallyEqual(existing, existingPublished, targetScreen, desiredRevision))
                continue;

            var localDraft = new ScadaScreen
            {
                Id = targetScreen.Id,
                Name = targetScreen.Name,
                Description = targetScreen.Description,
                Type = targetScreen.Type,
                CanvasWidth = targetScreen.CanvasWidth,
                CanvasHeight = targetScreen.CanvasHeight,
                MetadataJson = targetScreen.MetadataJson,
            };
            repository.SaveDraftAsync(localDraft, desiredRevision.DocumentJson, actor, summary)
                .GetAwaiter().GetResult();
            var validation = repository.ValidateAsync(localDraft.Id).GetAwaiter().GetResult();
            ThrowIfInvalid(validation, $"SCADA screen '{localDraft.Id}' validation");
            repository.PublishAsync(localDraft.Id, actor, summary).GetAwaiter().GetResult();
        }

        var existingTemplates = repository.GetTemplatesAsync().GetAwaiter().GetResult()
            .ToDictionary(x => x.Id, StringComparer.Ordinal);
        foreach (var targetTemplate in target.Templates
                     .Where(x => x.PublishedRevision.HasValue)
                     .OrderBy(x => x.Id, StringComparer.Ordinal))
        {
            var desiredDocument = ResolvePublishedTemplateDocument(target, targetTemplate);
            existingTemplates.TryGetValue(targetTemplate.Id, out var existing);
            string? existingPublishedDocument = null;
            if (existing?.PublishedRevision is int existingRevision)
            {
                existingPublishedDocument = repository.GetTemplateRevisionsAsync(targetTemplate.Id)
                    .GetAwaiter().GetResult()
                    .FirstOrDefault(x => x.Revision == existingRevision)?.DocumentJson;
            }

            if (TemplateSemanticallyEqual(existing, existingPublishedDocument, targetTemplate, desiredDocument))
                continue;

            repository.SaveTemplateAsync(new ScadaTemplate
            {
                Id = targetTemplate.Id,
                Name = targetTemplate.Name,
                Kind = targetTemplate.Kind,
                DocumentJson = desiredDocument,
            }, actor).GetAwaiter().GetResult();
            repository.PublishTemplateAsync(targetTemplate.Id, actor).GetAwaiter().GetResult();
        }
    }

    private static void ValidatePackageShape(ScadaPackage package)
    {
        if (package.Format != "EdgeGateway.Scada" || package.FormatVersion != 1 || package.SchemaCompatibility != "C6")
            throw new InvalidDataException("Unsupported SCADA package format or schema compatibility.");
        if (package.Screens.GroupBy(x => x.Id, StringComparer.Ordinal).Any(x => x.Count() > 1))
            throw new InvalidDataException("SCADA package contains duplicate screen identities.");
        if (package.Templates.GroupBy(x => x.Id, StringComparer.Ordinal).Any(x => x.Count() > 1))
            throw new InvalidDataException("SCADA package contains duplicate template identities.");

        foreach (var screen in package.Screens.Where(x => x.PublishedRevision.HasValue))
        {
            if (!package.Revisions.Any(x => x.ScreenId == screen.Id && x.Revision == screen.PublishedRevision!.Value))
                throw new InvalidDataException($"SCADA screen '{screen.Id}' has no payload for Published revision {screen.PublishedRevision}.");
        }

        foreach (var template in package.Templates.Where(x => x.PublishedRevision.HasValue))
            _ = ResolvePublishedTemplateDocument(package, template);
    }

    private static string ResolvePublishedTemplateDocument(ScadaPackage package, ScadaTemplate template)
    {
        var revision = package.TemplateRevisions.FirstOrDefault(x =>
            x.TemplateId == template.Id && x.Revision == template.PublishedRevision);
        if (revision is not null) return revision.DocumentJson;
        if (template.PublishedRevision == template.DraftRevision) return template.DocumentJson;
        throw new InvalidDataException(
            $"SCADA template '{template.Id}' has no payload for Published revision {template.PublishedRevision}.");
    }

    private static bool ScreenSemanticallyEqual(
        ScadaScreen? current,
        ScadaScreenRevision? currentPublished,
        ScadaScreen target,
        ScadaScreenRevision targetPublished)
    {
        if (current is null || currentPublished is null) return false;
        return string.Equals(current.Name, target.Name, StringComparison.Ordinal)
               && string.Equals(current.Description, target.Description, StringComparison.Ordinal)
               && string.Equals(current.Type, target.Type, StringComparison.Ordinal)
               && current.CanvasWidth == target.CanvasWidth
               && current.CanvasHeight == target.CanvasHeight
               && JsonTextEqual(current.MetadataJson, target.MetadataJson)
               && JsonTextEqual(currentPublished.DocumentJson, targetPublished.DocumentJson);
    }

    private static bool TemplateSemanticallyEqual(
        ScadaTemplate? current,
        string? currentPublishedDocument,
        ScadaTemplate target,
        string targetPublishedDocument)
    {
        if (current is null || currentPublishedDocument is null) return false;
        return string.Equals(current.Name, target.Name, StringComparison.Ordinal)
               && string.Equals(current.Kind, target.Kind, StringComparison.Ordinal)
               && JsonTextEqual(currentPublishedDocument, targetPublishedDocument);
    }

    private static bool JsonTextEqual(string left, string right) =>
        CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(CanonicalJson(left))),
            SHA256.HashData(Encoding.UTF8.GetBytes(CanonicalJson(right))));

    private static string CanonicalJson(string value)
    {
        try
        {
            using var document = JsonDocument.Parse(value, new JsonDocumentOptions { MaxDepth = 64 });
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                WriteCanonical(writer, document.RootElement);
                writer.Flush();
            }
            return Encoding.UTF8.GetString(stream.ToArray());
        }
        catch (JsonException)
        {
            return value;
        }
    }

    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject().OrderBy(x => x.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonical(writer, property.Value);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray()) WriteCanonical(writer, item);
                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                writer.WriteStringValue(element.GetString());
                break;
            case JsonValueKind.Number:
                writer.WriteRawValue(element.GetRawText(), skipInputValidation: false);
                break;
            case JsonValueKind.True:
                writer.WriteBooleanValue(true);
                break;
            case JsonValueKind.False:
                writer.WriteBooleanValue(false);
                break;
            default:
                writer.WriteNullValue();
                break;
        }
    }

    private static void ThrowIfInvalid(ScadaValidationResult result, string context)
    {
        if (result.IsValid) return;
        throw new InvalidDataException(
            context + " failed: " +
            string.Join(" ", result.Issues
                .Where(x => string.Equals(x.Severity, "Error", StringComparison.OrdinalIgnoreCase))
                .Select(x => $"[{x.Code}] {x.Message}")));
    }
}
