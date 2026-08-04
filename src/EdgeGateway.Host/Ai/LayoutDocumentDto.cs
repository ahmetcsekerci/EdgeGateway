using System.Text.Json.Serialization;

namespace EdgeGateway.Host.Ai;

/// <summary>
/// <c>layout_json</c> içine yazılan belge — ön yüzdeki
/// <c>components/scada-widgets/types.ts › LayoutDocument</c> ile birebir eşleşir.
///
/// Anonim tip yerine somut DTO kullanılır: Native AOT altında reflection
/// tabanlı serileştirme çalışmaz, source-generated bağlam zorunludur.
/// </summary>
public sealed class LayoutDocumentDto
{
    [JsonPropertyName("widgets")]
    public List<WidgetModelDto> Widgets { get; set; } = new();

    [JsonPropertyName("canvas")]
    public CanvasSettingsDto Canvas { get; set; } = new();
}

/// <summary>Tuval ayarları (ön yüz CanvasSettings karşılığı).</summary>
public sealed class CanvasSettingsDto
{
    [JsonPropertyName("background")] public string Background { get; set; } = "#0b1220";
    [JsonPropertyName("backgroundImage")] public string BackgroundImage { get; set; } = "";
    [JsonPropertyName("gridSize")] public int GridSize { get; set; } = 10;
    [JsonPropertyName("showGrid")] public bool ShowGrid { get; set; } = true;
}

/// <summary>Tek widget (ön yüz WidgetModel karşılığı).</summary>
public sealed class WidgetModelDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("type")] public string Type { get; set; } = string.Empty;
    [JsonPropertyName("x")] public int X { get; set; }
    [JsonPropertyName("y")] public int Y { get; set; }
    [JsonPropertyName("w")] public int W { get; set; }
    [JsonPropertyName("h")] public int H { get; set; }
    [JsonPropertyName("z")] public int Z { get; set; }
    [JsonPropertyName("title")] public string Title { get; set; } = string.Empty;
    [JsonPropertyName("color")] public string Color { get; set; } = "#22d3ee";
    [JsonPropertyName("binding")] public WidgetBindingDto Binding { get; set; } = new();
}

/// <summary>Widget bağlama kuralları (ön yüz WidgetBinding karşılığı).</summary>
public sealed class WidgetBindingDto
{
    [JsonPropertyName("tagId")] public string? TagId { get; set; }
    [JsonPropertyName("tagIds")] public List<string> TagIds { get; set; } = new();
    [JsonPropertyName("min")] public double Min { get; set; }
    [JsonPropertyName("max")] public double Max { get; set; } = 100;
    [JsonPropertyName("unit")] public string Unit { get; set; } = string.Empty;
    [JsonPropertyName("decimals")] public int Decimals { get; set; } = 1;
}
