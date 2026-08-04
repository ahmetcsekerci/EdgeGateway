using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Ai;

/// <summary>
/// Kural tabanlı (deterministik) düzen üretici.
///
/// LLM yoksa veya çağrı başarısız olursa "Create with AI" düğmesinin HER ZAMAN
/// geçerli bir düzen üretmesini sağlar. Ayrıca LLM çıktısının doğrulanmasında
/// referans olarak kullanılır (aynı geometri kuralları).
///
/// Yerleşim: soldan sağa P&amp;ID akışı — seviye → dönen ekipman → vana →
/// ölçüm → durum → güç → tanı. Her satır ızgaraya hizalanır, çakışma olmaz.
/// </summary>
public static class HeuristicLayoutGenerator
{
    // Tuval yerleşim sabitleri (1920×1080 saha panosuna göre).
    private const int MarginX = 60;
    private const int MarginY = 70;
    private const int GapX = 40;
    private const int GapY = 40;
    private const int CanvasWidth = 1820;

    /// <summary>Sayfa başına azami widget — kalabalık ekran okunabilirliği bozar.</summary>
    private const int MaxWidgetsPerPage = 9;

    /// <summary>Üst sınır: 3 sayfa (şartname).</summary>
    private const int MaxPages = 3;

    /// <summary>SCADA süreç ekranı düzeni üretir.</summary>
    public static List<AiPage> GenerateScada(List<ClassifiedTag> tags, string pageTarget)
    {
        var perPage = ResolvePerPage(tags.Count, pageTarget);
        var pages = new List<AiPage>();

        foreach (var chunk in Chunk(tags, perPage).Take(MaxPages))
        {
            var page = new AiPage { Name = TagClassifier.PageNameFor(chunk, pages.Count + 1) };
            LayoutRow(page, chunk, dashboard: false);
            pages.Add(page);
        }

        EnsureUniquePageNames(pages);
        return pages;
    }

    /// <summary>Yönetici panosu düzeni üretir (KPI + trend + gösterge + alarm).</summary>
    public static List<AiPage> GenerateDashboard(List<ClassifiedTag> tags, string pageTarget)
    {
        var pages = new List<AiPage>();

        // --- Sayfa 1: KPI şeridi + trend + alarm rozeti ---
        var first = new AiPage { Name = "Plant KPI Overview" };
        var z = 1;

        // Üst şerit: en fazla 4 KPI kartı — önce hesaplanan/güç etiketleri.
        var kpiSource = tags
            .OrderBy(t => t.Role switch
            {
                TagRole.Calculated => 0,
                TagRole.Power => 1,
                TagRole.Measurement => 2,
                _ => 3,
            })
            .Take(4)
            .ToList();

        var x = MarginX;
        foreach (var t in kpiSource)
        {
            first.Widgets.Add(new AiWidget
            {
                Id = NextId("kpi", z),
                Type = "kpiCard",
                Title = t.Display,
                X = x, Y = MarginY, W = 260, H = 120, Z = z++,
                Color = TagClassifier.SuggestColor(t.Role),
                TagId = t.TagId,
                Min = 0,
                Max = TagClassifier.SuggestMax(t),
                Unit = t.Tag.Unit,
                Decimals = 1,
            });
            x += 260 + GapX;
        }

        // Aktif alarm sayacı (etiket bağlantısı gerektirmez).
        first.Widgets.Add(new AiWidget
        {
            Id = NextId("alarms", z),
            Type = "alarmBadge",
            Title = "Active Alarms",
            X = x, Y = MarginY, W = 220, H = 120, Z = z++,
            Color = "#ef4444",
        });

        // Çoklu etiket trendi — sayısal etiketlerin ilk 4'ü.
        var trendTags = tags
            .Where(t => t.Role is TagRole.Measurement or TagRole.Power or TagRole.Level or TagRole.Calculated)
            .Take(4)
            .Select(t => t.TagId)
            .ToList();

        if (trendTags.Count > 0)
        {
            first.Widgets.Add(new AiWidget
            {
                Id = NextId("trend", z),
                Type = "trend",
                Title = "Process Trend Comparison",
                X = MarginX, Y = MarginY + 120 + GapY, W = 900, H = 300, Z = z++,
                Color = "#22d3ee",
                TagIds = trendTags,
            });
        }

        // Durum matrisi — geri kalan etiketlerin özeti.
        var matrixTags = tags.Select(t => t.TagId).Take(12).ToList();
        if (matrixTags.Count > 0)
        {
            first.Widgets.Add(new AiWidget
            {
                Id = NextId("matrix", z),
                Type = "statusMatrix",
                Title = "Plant Status Matrix",
                X = MarginX + 900 + GapX, Y = MarginY + 120 + GapY, W = 420, H = 300, Z = z++,
                Color = "#22c55e",
                TagIds = matrixTags,
            });
        }

        pages.Add(first);

        // --- Sayfa 2: gösterge duvarı (tek sayfa istenmediyse) ---
        if (pageTarget != AiPageTargets.Single)
        {
            var dialTags = tags
                .Where(t => t.Role is TagRole.Measurement or TagRole.Level or TagRole.Power)
                .Skip(0)
                .Take(8)
                .ToList();

            if (dialTags.Count > 2)
            {
                var second = new AiPage { Name = "Instrumentation Detail" };
                LayoutRow(second, dialTags, dashboard: true);
                pages.Add(second);
            }
        }

        EnsureUniquePageNames(pages);
        return pages;
    }

    // ------------------------------------------------------------- yerleşim

    /// <summary>
    /// Widget'ları soldan sağa satırlara yerleştirir; satır sonunda alta iner.
    /// Çakışma imkânsızdır çünkü imleç her zaman ilerler.
    /// </summary>
    private static void LayoutRow(AiPage page, List<ClassifiedTag> tags, bool dashboard)
    {
        var x = MarginX;
        var y = MarginY;
        var rowHeight = 0;
        var z = page.Widgets.Count + 1;

        foreach (var t in tags)
        {
            var type = dashboard
                ? TagClassifier.ToDashboardWidget(t.Role)
                : TagClassifier.ToScadaWidget(t.Role);

            var (w, h) = SizeFor(type);

            // Satır taşarsa alt satıra geç.
            if (x + w > CanvasWidth)
            {
                x = MarginX;
                y += rowHeight + GapY;
                rowHeight = 0;
            }

            page.Widgets.Add(new AiWidget
            {
                Id = NextId(type, z),
                Type = type,
                Title = t.Display,
                X = x, Y = y, W = w, H = h, Z = z++,
                Color = TagClassifier.SuggestColor(t.Role),
                TagId = t.TagId,
                Min = 0,
                Max = TagClassifier.SuggestMax(t),
                Unit = t.Tag.Unit,
                Decimals = t.Role is TagRole.DiscreteState or TagRole.Fault ? 0 : 1,
            });

            x += w + GapX;
            rowHeight = Math.Max(rowHeight, h);
        }
    }

    /// <summary>Widget tipine göre standart boyut.</summary>
    private static (int W, int H) SizeFor(string type) => type switch
    {
        "tank" => (170, 250),
        "pump" => (150, 150),
        "valve" => (150, 130),
        "gauge" or "dial" => (200, 180),
        "indicator" => (130, 130),
        "multistate" => (200, 90),
        "valueLabel" => (200, 100),
        "kpiCard" => (260, 120),
        "trend" => (900, 300),
        "statusMatrix" => (420, 300),
        "alarmBadge" => (220, 120),
        _ => (180, 150),
    };

    /// <summary>Sayfa hedefine göre sayfa başına widget sayısını çözer.</summary>
    private static int ResolvePerPage(int total, string pageTarget) => pageTarget switch
    {
        // Tek ekran: hepsi tek sayfada (yine de makul bir tavan).
        AiPageTargets.Single => Math.Max(1, Math.Min(total, 24)),

        // Çok sayfa: 3 sayfaya mümkün olduğunca dengeli dağıt.
        AiPageTargets.MultiPage => Math.Max(1, (int)Math.Ceiling(total / (double)MaxPages)),

        // Otomatik: sayfa başına en fazla MaxWidgetsPerPage.
        _ => MaxWidgetsPerPage,
    };

    private static IEnumerable<List<T>> Chunk<T>(List<T> source, int size)
    {
        if (size <= 0) size = 1;
        for (var i = 0; i < source.Count; i += size)
        {
            yield return source.GetRange(i, Math.Min(size, source.Count - i));
        }
    }

    private static string NextId(string prefix, int index) =>
        $"{prefix}_{index}_{Guid.NewGuid().ToString("N")[..6]}";

    /// <summary>Aynı adlı sayfaları numaralandırır (düzen seçicide karışmasın).</summary>
    private static void EnsureUniquePageNames(List<AiPage> pages)
    {
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in pages)
        {
            if (seen.TryGetValue(p.Name, out var count))
            {
                seen[p.Name] = ++count;
                p.Name = $"{p.Name} ({count})";
            }
            else
            {
                seen[p.Name] = 1;
            }
        }
    }
}
