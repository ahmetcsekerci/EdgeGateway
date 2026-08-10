namespace EdgeGateway.Host.Ai;

/// <summary>Üretim odağı — hangi etiketlerin ekrana alınacağını belirler.</summary>
public static class AiFocusModes
{
    /// <summary>Tüm tesis: süreç + yardımcı + analitik.</summary>
    public const string Complete = "complete";

    /// <summary>Yalnızca kritik süreç ekipmanı (tank, pompa, vana, sıcaklık/basınç).</summary>
    public const string CriticalProcess = "critical";

    /// <summary>Güç, enerji ve hesaplanan analitik etiketleri.</summary>
    public const string PowerAnalytics = "power";

    /// <summary>Kanonik değere sabitler ("analytics" → "power" takma adı dâhil).</summary>
    public static string Normalize(string? v) => (v ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        Complete => Complete,
        CriticalProcess => CriticalProcess,
        PowerAnalytics or "analytics" => PowerAnalytics,
        _ => Complete,
    };

    public static bool IsValid(string? v)
    {
        var n = (v ?? string.Empty).Trim().ToLowerInvariant();
        return n is Complete or CriticalProcess or PowerAnalytics or "analytics";
    }
}

/// <summary>Hedeflenen sayfa sayısı stratejisi.</summary>
public static class AiPageTargets
{
    public const string Auto = "auto";
    public const string Single = "single";
    public const string MultiPage = "multi";

    /// <summary>Kanonik değere sabitler ("multipage" → "multi" takma adı dâhil).</summary>
    public static string Normalize(string? v) => (v ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        Single => Single,
        MultiPage or "multipage" => MultiPage,
        _ => Auto,
    };

    public static bool IsValid(string? v)
    {
        var n = (v ?? string.Empty).Trim().ToLowerInvariant();
        return n is Auto or Single or MultiPage or "multipage";
    }
}

/// <summary>AI düzen üretim isteği.</summary>
public sealed class AiGenerateRequest
{
    /// <summary><see cref="AiFocusModes"/>.</summary>
    public string FocusMode { get; set; } = AiFocusModes.Complete;

    /// <summary><see cref="AiPageTargets"/>.</summary>
    public string PageTarget { get; set; } = AiPageTargets.Auto;

    /// <summary>Üretilen sayfalar veritabanına yazılsın mı? (varsayılan: evet)</summary>
    public bool Persist { get; set; } = true;

    /// <summary>
    /// true ise mevcut aynı tipteki AI üretimi sayfalar silinip yenisi yazılır.
    /// false ise yeni sayfalar eklenir.
    /// </summary>
    public bool ReplaceExisting { get; set; } = true;
}

/// <summary>Üretilen tek bir widget (kablo formatı — ön yüz WidgetModel'ine çevrilir).</summary>
public sealed class AiWidget
{
    public string Id { get; set; } = string.Empty;
    public string Type { get; set; } = "valueLabel";
    public string Title { get; set; } = string.Empty;

    public int X { get; set; }
    public int Y { get; set; }
    public int W { get; set; } = 160;
    public int H { get; set; } = 140;
    public int Z { get; set; } = 1;

    public string Color { get; set; } = "#22d3ee";

    /// <summary>Birincil değer etiketi (fiziksel veya hesaplanan).</summary>
    public string? TagId { get; set; }

    /// <summary>Çoklu etiket kullanan widget'lar (trend, statusMatrix, barChart).</summary>
    public List<string> TagIds { get; set; } = new();

    public double Min { get; set; }
    public double Max { get; set; } = 100;
    public string Unit { get; set; } = string.Empty;
    public int Decimals { get; set; } = 1;
}

/// <summary>Üretilen tek bir sayfa.</summary>
public sealed class AiPage
{
    public string Name { get; set; } = string.Empty;
    public List<AiWidget> Widgets { get; set; } = new();
}

/// <summary>AI üretim yanıtı.</summary>
public sealed class AiGenerateResponse
{
    /// <summary>scada_process | executive_dashboard</summary>
    public string Type { get; set; } = string.Empty;

    public List<AiPage> Pages { get; set; } = new();

    /// <summary>"deepseek" | "heuristic" — düzeni hangi motor üretti.</summary>
    public string Engine { get; set; } = "heuristic";

    /// <summary>Model adı (LLM kullanıldıysa).</summary>
    public string? Model { get; set; }

    /// <summary>Kullanıcıya gösterilecek açıklama (ör. neden geri düşüldü).</summary>
    public string? Notice { get; set; }

    /// <summary>Değerlendirmeye alınan etiket sayısı.</summary>
    public int TagsConsidered { get; set; }

    /// <summary>Yerleştirilen widget sayısı.</summary>
    public int WidgetsPlaced { get; set; }

    public long ElapsedMs { get; set; }

    /// <summary>Kalıcı hâle getirilen düzen kimlikleri (Persist=true ise).</summary>
    public List<string> SavedLayoutIds { get; set; } = new();

    /// <summary>Doğrulama sırasında atılan/düzeltilen öğelerin özeti.</summary>
    public List<string> Warnings { get; set; } = new();
}
