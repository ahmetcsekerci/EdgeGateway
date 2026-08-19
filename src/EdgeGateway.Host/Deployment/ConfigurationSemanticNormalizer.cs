using System.Text.Json;
using System.Text.Json.Nodes;

namespace EdgeGateway.Host.Deployment;

/// <summary>
/// Removes target-local persistence metadata that must not turn otherwise identical
/// industrial configuration into a deployment change. The signed package remains
/// untouched; this normalized projection is used only for diff and drift detection.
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

        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
    }
}
