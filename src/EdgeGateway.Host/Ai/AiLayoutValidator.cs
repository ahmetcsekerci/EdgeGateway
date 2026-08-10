using System.Text.Json;

namespace EdgeGateway.Host.Ai;

/// <summary>
/// LLM çıktısını sisteme almadan önce doğrulayan ve düzelten katman.
///
/// Model çıktısı GÜVENİLMEZ kabul edilir. Burada:
///   • Bilinmeyen widget tipleri atılır,
///   • Var olmayan / uydurulmuş etiket kimlikleri temizlenir,
///   • Geometri tuval sınırlarına kırpılır ve çakışmalar çözülür,
///   • Sayfa/widget sayısı üst sınırlara indirilir.
///
/// Böylece bozuk ya da kötü niyetli bir yanıt en fazla "eksik bir düzen"
/// üretir; hiçbir durumda geçersiz veri kalıcı hâle gelmez.
/// </summary>
public static class AiLayoutValidator
{
    // Uzamsal sözleşme tek kaynaktan (AiCanvas): 1200×700, iç sınır x+w≤1180, y+h≤660.
    // Sayfa/widget tavanları KAPSAMA için cömert tutulur (complete modda etiket
    // düşürülmemeli); yalnızca patolojik dev çıktıları sınırlar.
    private const int MaxWidgetsPerPage = 40;
    private const int MaxPages = 12;

    /// <summary>SCADA süreç ekranında izin verilen tipler.</summary>
    private static readonly HashSet<string> ScadaTypes = new(StringComparer.Ordinal)
    {
        "tank", "pump", "valve", "pipe", "motor", "conveyor",
        "gauge", "indicator", "multistate", "valueLabel",
        "toggle", "setpoint", "commandToggle", "pushButton", "slider",
    };

    /// <summary>Yönetici panosunda izin verilen tipler.</summary>
    private static readonly HashSet<string> DashboardTypes = new(StringComparer.Ordinal)
    {
        "kpiCard", "dial", "trend", "barChart", "statusMatrix", "alarmBadge",
        "gauge", "valueLabel", "indicator", "multistate",
    };

    /// <summary>Etiket bağlantısı gerektirmeyen tipler.</summary>
    private static readonly HashSet<string> NoBindingTypes = new(StringComparer.Ordinal)
    {
        "alarmBadge",
    };

    /// <summary>Birden çok etiket kullanan tipler.</summary>
    private static readonly HashSet<string> MultiTagTypes = new(StringComparer.Ordinal)
    {
        "trend", "barChart", "statusMatrix",
    };

    /// <summary>Doğrulama sonucu.</summary>
    public sealed class ValidationResult
    {
        public List<AiPage> Pages { get; init; } = new();
        public List<string> Warnings { get; init; } = new();
        public bool HasUsableContent => Pages.Any(p => p.Widgets.Count > 0);
    }

    /// <summary>
    /// Modelin döndürdüğü ham JSON metnini çözer ve doğrular.
    /// Çözülemezse <c>null</c> döner (çağıran sezgisel motora düşer).
    /// </summary>
    public static ValidationResult? ParseAndValidate(
        string rawJson,
        string layoutType,
        IReadOnlyCollection<string> knownTagIds,
        List<string> warnings)
    {
        LlmLayoutDocument? doc;
        try
        {
            // Model bazen JSON'u ```json ... ``` içine sarar.
            var cleaned = StripCodeFence(rawJson);
            doc = JsonSerializer.Deserialize(cleaned, AiJsonContext.Default.LlmLayoutDocument);
        }
        catch (JsonException ex)
        {
            warnings.Add($"LLM yanıtı JSON olarak çözülemedi: {ex.Message}");
            return null;
        }

        if (doc?.Pages is null || doc.Pages.Count == 0)
        {
            warnings.Add("LLM yanıtında sayfa bulunmadı.");
            return null;
        }

        var allowed = layoutType == "executive_dashboard" ? DashboardTypes : ScadaTypes;
        var known = new HashSet<string>(knownTagIds, StringComparer.Ordinal);
        var pages = new List<AiPage>();

        foreach (var llmPage in doc.Pages.Take(MaxPages))
        {
            var page = new AiPage
            {
                Name = Clean(llmPage.Name, 60) is { Length: > 0 } n ? n : $"Page {pages.Count + 1}",
            };

            foreach (var lw in (llmPage.Widgets ?? new List<LlmWidget>()).Take(MaxWidgetsPerPage))
            {
                var widget = ValidateWidget(lw, allowed, known, warnings);
                if (widget is not null)
                {
                    widget.Z = page.Widgets.Count + 1;
                    page.Widgets.Add(widget);
                }
            }

            if (page.Widgets.Count > 0)
            {
                ResolveOverlaps(page.Widgets, warnings);
                pages.Add(page);
            }
        }

        if (pages.Count == 0)
        {
            warnings.Add("LLM çıktısında geçerli widget kalmadı.");
            return null;
        }

        return new ValidationResult { Pages = pages, Warnings = warnings };
    }

    // --------------------------------------------------------------- widget

    private static AiWidget? ValidateWidget(
        LlmWidget lw,
        HashSet<string> allowedTypes,
        HashSet<string> knownTags,
        List<string> warnings)
    {
        var type = (lw.Type ?? string.Empty).Trim();

        if (!allowedTypes.Contains(type))
        {
            warnings.Add($"Bilinmeyen widget tipi atıldı: '{Clean(type, 24)}'");
            return null;
        }

        var widget = new AiWidget
        {
            Id = $"ai_{Guid.NewGuid().ToString("N")[..8]}",
            Type = type,
            Title = Clean(lw.Title, 48),
            Color = ValidateColor(lw.Color),
            Unit = Clean(lw.Unit, 12),
            Min = lw.Min is { } mn && double.IsFinite(mn) ? mn : 0,
            Max = lw.Max is { } mx && double.IsFinite(mx) && mx > (lw.Min ?? 0) ? mx : 100,
            Decimals = 1,
        };

        // --- bağlama ---
        if (MultiTagTypes.Contains(type))
        {
            var ids = (lw.TagIds ?? new List<string>())
                .Concat(lw.Bindings?.Values ?? Enumerable.Empty<string>())
                .Select(x => x?.Trim() ?? string.Empty)
                .Where(knownTags.Contains)
                .Distinct(StringComparer.Ordinal)
                .Take(8)
                .ToList();

            if (ids.Count == 0)
            {
                warnings.Add($"'{type}' widget'ı geçerli etiket içermediği için atıldı.");
                return null;
            }
            widget.TagIds = ids;
        }
        else if (!NoBindingTypes.Contains(type))
        {
            // Tek değerli widget: bindings sözlüğündeki ilk GEÇERLİ etiketi al.
            var candidate = (lw.Bindings?.Values ?? Enumerable.Empty<string>())
                .Concat(lw.TagIds ?? new List<string>())
                .Select(x => x?.Trim() ?? string.Empty)
                .FirstOrDefault(knownTags.Contains);

            if (string.IsNullOrEmpty(candidate))
            {
                // Modelin uydurduğu etiket — bu widget anlamsız, at.
                var attempted = lw.Bindings?.Values.FirstOrDefault() ?? "(yok)";
                warnings.Add(
                    $"'{Clean(widget.Title, 24)}' atıldı: bilinmeyen etiket '{Clean(attempted, 40)}'");
                return null;
            }

            widget.TagId = candidate;
        }

        // --- geometri (1200×700 sınırlarına kırpılır) ---
        var (defW, defH) = AiCanvas.SizeFor(type);
        widget.W = ClampInt(lw.W, AiCanvas.MinSize, AiCanvas.InnerWidth, defW);
        widget.H = ClampInt(lw.H, AiCanvas.MinSize, AiCanvas.InnerHeight, defH);
        // x ≥ 40 ve x + w ≤ 1180 ; y ≥ 40 ve y + h ≤ 660.
        widget.X = SnapClamp(lw.X, AiCanvas.Pad, AiCanvas.Right - widget.W);
        widget.Y = SnapClamp(lw.Y, AiCanvas.Pad, AiCanvas.Bottom - widget.H);

        return widget;
    }

    /// <summary>
    /// Çakışan widget'ları aşağı kaydırarak ayırır.
    /// Model "çakışmasın" talimatına her zaman uymaz; operatör ekranında
    /// üst üste binen bileşen kabul edilemez.
    /// </summary>
    private static void ResolveOverlaps(List<AiWidget> widgets, List<string> warnings)
    {
        const int gap = AiCanvas.Gap;
        var moved = 0;

        for (var i = 1; i < widgets.Count; i++)
        {
            var guard = 0;
            while (guard++ < 60 && widgets.Take(i).Any(prev => Intersects(prev, widgets[i])))
            {
                var blocker = widgets.Take(i).First(prev => Intersects(prev, widgets[i]));
                widgets[i].Y = blocker.Y + blocker.H + gap;

                // Tuvalin altına taşarsa yeni sütuna (sağa) geç.
                if (widgets[i].Y + widgets[i].H > AiCanvas.Bottom)
                {
                    widgets[i].Y = AiCanvas.Pad;
                    widgets[i].X = Math.Min(blocker.X + blocker.W + gap, AiCanvas.Right - widgets[i].W);
                }
                moved++;
            }

            // Nihai güvence: her widget kesinlikle 1200×700 sınırları içinde kalır.
            widgets[i].X = Math.Clamp(widgets[i].X, AiCanvas.Pad, AiCanvas.Right - widgets[i].W);
            widgets[i].Y = Math.Clamp(widgets[i].Y, AiCanvas.Pad, AiCanvas.Bottom - widgets[i].H);
        }

        if (moved > 0)
        {
            warnings.Add($"{moved} widget çakışmayı önlemek için yeniden konumlandırıldı.");
        }
    }

    private static bool Intersects(AiWidget a, AiWidget b) =>
        a.X < b.X + b.W && a.X + a.W > b.X &&
        a.Y < b.Y + b.H && a.Y + a.H > b.Y;

    // ---------------------------------------------------------- yardımcılar

    private static int ClampInt(double value, int min, int max, int fallback)
    {
        if (!double.IsFinite(value) || value < min) return fallback;
        return (int)Math.Clamp(Math.Round(value), min, max);
    }

    private static int SnapClamp(double value, int min, int max)
    {
        if (!double.IsFinite(value)) return min;
        var snapped = Math.Round(value / 10.0) * 10.0;
        return (int)Math.Clamp(snapped, min, Math.Max(min, max));
    }

    /// <summary>Yalnızca #rgb / #rrggbb kabul edilir (CSS enjeksiyonu önlenir).</summary>
    private static string ValidateColor(string? color)
    {
        var c = color?.Trim();
        if (string.IsNullOrEmpty(c) || c[0] != '#' || (c.Length != 4 && c.Length != 7))
        {
            return "#22d3ee";
        }

        for (var i = 1; i < c.Length; i++)
        {
            if (!Uri.IsHexDigit(c[i])) return "#22d3ee";
        }

        return c;
    }

    /// <summary>Metni kırpar ve kontrol karakterlerini temizler.</summary>
    private static string Clean(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;

        var chars = value
            .Where(ch => !char.IsControl(ch))
            .Take(maxLength)
            .ToArray();

        return new string(chars).Trim();
    }

    /// <summary>Modelin sardığı ```json ... ``` çitini kaldırır.</summary>
    private static string StripCodeFence(string raw)
    {
        var s = raw.Trim();
        if (!s.StartsWith("```", StringComparison.Ordinal)) return s;

        var firstNewline = s.IndexOf('\n');
        if (firstNewline < 0) return s;

        s = s[(firstNewline + 1)..];
        var fenceEnd = s.LastIndexOf("```", StringComparison.Ordinal);
        return (fenceEnd >= 0 ? s[..fenceEnd] : s).Trim();
    }
}
