namespace EdgeGateway.Host.Ai;

/// <summary>
/// Kural tabanlı (deterministik) düzen üretici — LLM yoksa/başarısızsa devreye girer
/// ve <see cref="AiLayoutGeneratorService"/> tarafından tam-kapsama telafisinde de
/// kullanılır.
///
/// Semantik gruplama + raf (shelf) paketleme: etiketler süreç akış sırasında
/// (seviye → dönen ekipman → vana → ölçüm → durum → güç → tanı) soldan sağa
/// satırlara dizilir; satır dolunca alta iner, sayfa dolunca yeni sayfaya geçer.
/// Her widget <see cref="AiCanvas"/> sınırları (1200×700, x+w≤1180, y+h≤660)
/// içinde kalır ve çakışma matematiksel olarak imkânsızdır (imleç hep ilerler).
/// </summary>
public static class HeuristicLayoutGenerator
{
    private const int Pad = AiCanvas.Pad;
    private const int Gap = AiCanvas.Gap;

    /// <summary>SCADA süreç ekranı düzeni üretir (tam kapsama; single = tek sayfa).</summary>
    public static List<AiPage> GenerateScada(List<ClassifiedTag> tags, string pageTarget)
    {
        var pages = PackPages(tags, TagClassifier.ToScadaWidget, pageTarget);
        Finalize(pages);
        return pages;
    }

    /// <summary>Yönetici panosu düzeni: KPI şeridi + trend + matris, ardından gösterge sayfaları.</summary>
    public static List<AiPage> GenerateDashboard(List<ClassifiedTag> tags, string pageTarget)
    {
        var pages = new List<AiPage>();
        var first = new AiPage { Name = "Plant KPI Overview" };
        var z = 1;

        // Şerit 1 — en fazla 5 KPI kartı (önce hesaplanan/güç), 170×90.
        var (kw, kh) = AiCanvas.SizeFor("kpiCard");
        var kpiSource = tags
            .OrderBy(t => t.Role switch
            {
                TagRole.Calculated => 0,
                TagRole.Power => 1,
                TagRole.Measurement => 2,
                _ => 3,
            })
            .Take(5)
            .ToList();

        var x = Pad;
        foreach (var t in kpiSource)
        {
            first.Widgets.Add(MakeWidget(t, "kpiCard", x, Pad, kw, kh, z++));
            x += kw + Gap;
        }

        // Aktif alarm rozeti (bağlama gerektirmez).
        var (aw, ah) = AiCanvas.SizeFor("alarmBadge");
        if (x + aw <= AiCanvas.Right)
        {
            first.Widgets.Add(new AiWidget
            {
                Id = NextId("alarms", z), Type = "alarmBadge", Title = "Active Alarms",
                X = x, Y = Pad, W = aw, H = ah, Z = z++, Color = "#ef4444",
            });
        }

        // Şerit 2 — trend (560×240) + durum matrisi (340×260).
        var bandY = Pad + kh + Gap;
        var trendTags = tags
            .Where(t => t.Role is TagRole.Measurement or TagRole.Power or TagRole.Level or TagRole.Calculated)
            .Take(6).Select(t => t.TagId).ToList();
        var (tw, th) = AiCanvas.SizeFor("trend");
        if (trendTags.Count > 0)
        {
            first.Widgets.Add(new AiWidget
            {
                Id = NextId("trend", z), Type = "trend", Title = "Process Trend Comparison",
                X = Pad, Y = bandY, W = tw, H = th, Z = z++, Color = "#22d3ee", TagIds = trendTags,
            });
        }

        var matrixTags = tags.Select(t => t.TagId).Take(16).ToList();
        var (mw, mh) = AiCanvas.SizeFor("statusMatrix");
        if (matrixTags.Count > 0 && Pad + tw + Gap + mw <= AiCanvas.Right)
        {
            first.Widgets.Add(new AiWidget
            {
                Id = NextId("matrix", z), Type = "statusMatrix", Title = "Plant Status Matrix",
                X = Pad + tw + Gap, Y = bandY, W = mw, H = mh, Z = z++, Color = "#22c55e", TagIds = matrixTags,
            });
        }

        pages.Add(first);

        // Sonraki sayfalar — gösterge duvarı (tek ekran istenmediyse).
        if (pageTarget != AiPageTargets.Single)
        {
            var dialTags = tags
                .Where(t => t.Role is TagRole.Measurement or TagRole.Level or TagRole.Power)
                .ToList();
            if (dialTags.Count > 2)
            {
                var dialPages = PackPages(dialTags, TagClassifier.ToDashboardWidget, pageTarget);
                pages.AddRange(dialPages);
            }
        }

        Finalize(pages);
        return pages;
    }

    // ------------------------------------------------------------- paketleme

    /// <summary>
    /// Etiketleri 1200×700 sınırları içinde raf-paketler. <c>single</c> hedefinde
    /// yalnızca ilk sayfa üretilir (taşan etiketler bırakılır); aksi hâlde kapsama
    /// için gereken kadar sayfa açılır.
    /// </summary>
    private static List<AiPage> PackPages(
        List<ClassifiedTag> tags, Func<TagRole, string> typeOf, string pageTarget)
    {
        var pages = new List<AiPage> { new() };
        var page = pages[0];
        int x = Pad, y = Pad, rowH = 0;

        foreach (var t in tags)
        {
            var type = typeOf(t.Role);
            var (w, h) = AiCanvas.SizeFor(type);

            // Satır taşarsa alt satıra in.
            if (x + w > AiCanvas.Right)
            {
                x = Pad;
                y += rowH + Gap;
                rowH = 0;
            }

            // Sayfa taşarsa yeni sayfa (single hariç).
            if (y + h > AiCanvas.Bottom)
            {
                if (pageTarget == AiPageTargets.Single)
                {
                    break;
                }
                page = new AiPage();
                pages.Add(page);
                x = Pad;
                y = Pad;
                rowH = 0;
            }

            page.Widgets.Add(MakeWidget(t, type, x, y, w, h, page.Widgets.Count + 1));
            x += w + Gap;
            rowH = Math.Max(rowH, h);
        }

        pages.RemoveAll(p => p.Widgets.Count == 0);
        if (pages.Count == 0)
        {
            pages.Add(new AiPage());
        }
        return pages;
    }

    private static AiWidget MakeWidget(ClassifiedTag t, string type, int x, int y, int w, int h, int z) => new()
    {
        Id = NextId(type, z),
        Type = type,
        Title = t.Display,
        X = x, Y = y, W = w, H = h, Z = z,
        Color = TagClassifier.SuggestColor(t.Role),
        TagId = t.TagId,
        Min = 0,
        Max = TagClassifier.SuggestMax(t),
        Unit = t.Tag.Unit,
        Decimals = t.Role is TagRole.DiscreteState or TagRole.Fault ? 0 : 1,
    };

    // ---------------------------------------------------------- yardımcılar

    /// <summary>Her sayfaya semantik ad verir ve ad çakışmalarını numaralar.</summary>
    private static void Finalize(List<AiPage> pages)
    {
        for (var i = 0; i < pages.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(pages[i].Name))
            {
                pages[i].Name = PageNameForWidgets(pages[i], i + 1);
            }
        }
        EnsureUniquePageNames(pages);
    }

    /// <summary>Widget tiplerinden okunabilir sayfa adı türetir.</summary>
    private static string PageNameForWidgets(AiPage page, int pageNumber)
    {
        var types = page.Widgets.Select(w => w.Type).ToHashSet(StringComparer.Ordinal);
        if (types.Overlaps(new[] { "tank", "pump", "valve" }))
            return "Main Process & Equipment";
        if (types.Overlaps(new[] { "kpiCard", "trend", "statusMatrix" }))
            return "Power & Analytics";
        if (types.Overlaps(new[] { "indicator", "multistate" }) && !types.Contains("gauge"))
            return "Diagnostics & Status";
        if (types.Contains("gauge") || types.Contains("dial"))
            return "Instrumentation";
        return $"Process Overview {pageNumber}";
    }

    private static string NextId(string prefix, int index) =>
        $"{prefix}_{index}_{Guid.NewGuid().ToString("N")[..6]}";

    /// <summary>Aynı adlı sayfaları numaralandırır (düzen seçicide karışmasın).</summary>
    public static void EnsureUniquePageNames(List<AiPage> pages)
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
