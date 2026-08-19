using System.Text.Json;
using System.Text.Json.Nodes;

namespace EdgeGateway.Host.Deployment;

/// <summary>
/// Removes target-local persistence metadata that must not turn otherwise identical
/// industrial configuration into a deployment change. SCADA is projected to Published
/// runtime semantics so local revision numbers, drafts, timestamps and authors do not
/// create false drift between gateways.
/// </summary>
public static class ConfigurationSemanticNormalizer
{
    private static readonly IReadOnlyDictionary<string, string[]> IgnoredFields =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["connections"] = ["createdAt"],
            ["tags"] = ["id", "createdAt", "updatedAt", "configurationVersion", "configurationFingerprint"],
            ["dataRoutes"] = [],
            ["sites"] = ["createdAt", "updatedAt"],
            ["assets"] = ["createdAt", "updatedAt", "path"],
            ["devices"] = ["createdAt", "updatedAt"],
            ["assetTemplates"] = ["createdAt", "updatedAt"],
            ["layouts"] = ["updatedAt"],
            ["alarmRules"] = ["createdAt", "updatedAt", "configurationVersion"],
        };

    public static string Normalize(string json)
    {
        var root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { MaxDepth = 64 }) as JsonObject
            ?? throw new InvalidDataException("Portable configuration payload must be a JSON object.");

        foreach (var (domain, fields) in IgnoredFields)
        {
            if (root[domain] is not JsonArray array) continue;
            foreach (var node in array)
            {
                if (node is not JsonObject item) continue;
                foreach (var field in fields) item.Remove(field);
            }
        }

        if (root["scadaEngineering"] is JsonObject scada)
            root["scadaEngineering"] = BuildPublishedScadaProjection(scada);

        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
    }

    private static JsonArray BuildPublishedScadaProjection(JsonObject scada)
    {
        var projection = new JsonArray();
        var revisions = scada["revisions"] as JsonArray;
        var templateRevisions = scada["templateRevisions"] as JsonArray;

        if (scada["screens"] is JsonArray screens)
        {
            foreach (var node in screens)
            {
                if (node is not JsonObject screen) continue;
                var id = StringValue(screen, "id");
                var publishedRevision = IntValue(screen, "publishedRevision");
                if (string.IsNullOrWhiteSpace(id) || publishedRevision is null) continue;

                var published = FindRevision(revisions, "screenId", id, publishedRevision.Value);
                projection.Add(new JsonObject
                {
                    ["id"] = $"screen:{id}",
                    ["kind"] = "screen",
                    ["name"] = StringValue(screen, "name") ?? string.Empty,
                    ["description"] = StringValue(screen, "description") ?? string.Empty,
                    ["type"] = StringValue(screen, "type") ?? string.Empty,
                    ["canvasWidth"] = IntValue(screen, "canvasWidth") ?? 0,
                    ["canvasHeight"] = IntValue(screen, "canvasHeight") ?? 0,
                    ["metadata"] = ParseEmbeddedJson(StringValue(screen, "metadataJson") ?? "{}"),
                    ["document"] = published is null
                        ? JsonValue.Create($"<missing-published-screen-revision:{publishedRevision.Value}>")
                        : ParseEmbeddedJson(StringValue(published, "documentJson") ?? string.Empty),
                });
            }
        }

        if (scada["templates"] is JsonArray templates)
        {
            foreach (var node in templates)
            {
                if (node is not JsonObject template) continue;
                var id = StringValue(template, "id");
                var publishedRevision = IntValue(template, "publishedRevision");
                if (string.IsNullOrWhiteSpace(id) || publishedRevision is null) continue;

                var published = FindRevision(templateRevisions, "templateId", id, publishedRevision.Value);
                var document = published is not null
                    ? StringValue(published, "documentJson")
                    : publishedRevision == IntValue(template, "draftRevision")
                        ? StringValue(template, "documentJson")
                        : null;

                projection.Add(new JsonObject
                {
                    ["id"] = $"template:{id}",
                    ["kind"] = "template",
                    ["name"] = StringValue(template, "name") ?? string.Empty,
                    ["templateKind"] = StringValue(template, "kind") ?? string.Empty,
                    ["document"] = document is null
                        ? JsonValue.Create($"<missing-published-template-revision:{publishedRevision.Value}>")
                        : ParseEmbeddedJson(document),
                });
            }
        }

        var ordered = projection
            .OfType<JsonObject>()
            .OrderBy(x => StringValue(x, "id"), StringComparer.Ordinal)
            .Select(x => (JsonNode?)x.DeepClone())
            .ToArray();
        return new JsonArray(ordered);
    }

    private static JsonObject? FindRevision(
        JsonArray? revisions,
        string identityProperty,
        string identity,
        int revision)
    {
        if (revisions is null) return null;
        return revisions
            .OfType<JsonObject>()
            .FirstOrDefault(item =>
                string.Equals(StringValue(item, identityProperty), identity, StringComparison.Ordinal)
                && IntValue(item, "revision") == revision);
    }

    private static string? StringValue(JsonObject value, string property) =>
        value[property] is JsonValue json && json.TryGetValue<string>(out var result) ? result : null;

    private static int? IntValue(JsonObject value, string property) =>
        value[property] is JsonValue json && json.TryGetValue<int>(out var result) ? result : null;

    private static JsonNode? ParseEmbeddedJson(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return JsonValue.Create(string.Empty);
        try
        {
            return JsonNode.Parse(value, documentOptions: new JsonDocumentOptions { MaxDepth = 64 });
        }
        catch (JsonException)
        {
            // Invalid embedded content remains visible to semantic diff and will be
            // rejected by the SCADA candidate validator before activation.
            return JsonValue.Create(value);
        }
    }
}
