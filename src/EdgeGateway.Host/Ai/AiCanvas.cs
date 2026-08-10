namespace EdgeGateway.Host.Ai;

/// <summary>
/// Paylaşılan tuval geometrisi ve widget boyutları.
///
/// Üretilen her sayfa TEK bir operatör ekranına, standart bir ekranda kaydırma
/// çubuğu olmadan sığmalıdır. Bu yüzden mantıksal tuval 1200×700 px olarak
/// sabitlenir ve HER widget şu sınırlar içinde kalmalıdır:
///     x ≥ 40  ve  x + w ≤ 1180
///     y ≥ 40  ve  y + h ≤ 660
///
/// Hem <see cref="AiLayoutValidator"/> (LLM çıktısını sınırlar) hem de
/// <see cref="HeuristicLayoutGenerator"/> (kural tabanlı geri düşüş) bu tek
/// kaynağı kullanır; böylece iki yol da aynı uzamsal sözleşmeye uyar.
/// </summary>
public static class AiCanvas
{
    public const int Width = 1200;
    public const int Height = 700;

    /// <summary>Sol/üst iç kenar boşluğu (yerleşim buradan başlar).</summary>
    public const int Pad = 40;

    /// <summary>Sağ sınır: bir widget için x + w bunu aşamaz.</summary>
    public const int Right = 1180;

    /// <summary>Alt sınır: bir widget için y + h bunu aşamaz.</summary>
    public const int Bottom = 660;

    /// <summary>Widget'lar arası boşluk (çakışmasız, okunur yerleşim).</summary>
    public const int Gap = 24;

    /// <summary>En küçük kabul edilebilir widget kenarı.</summary>
    public const int MinSize = 60;

    /// <summary>Kullanılabilir iç genişlik (Right − Pad).</summary>
    public const int InnerWidth = Right - Pad;   // 1140

    /// <summary>Kullanılabilir iç yükseklik (Bottom − Pad).</summary>
    public const int InnerHeight = Bottom - Pad; // 620

    /// <summary>
    /// Widget tipine göre orantılı standart boyut (W, H).
    /// Şartnamedeki referans oranlar temel alınır; hepsi 1140×620 iç alana sığar.
    /// </summary>
    public static (int W, int H) SizeFor(string type) => type switch
    {
        "tank" => (130, 220),
        "pump" => (100, 100),
        "valve" => (90, 80),
        "pipe" => (200, 56),
        "motor" => (110, 110),
        "conveyor" => (220, 90),
        "gauge" => (140, 140),
        "dial" => (140, 140),
        "indicator" => (90, 90),
        "multistate" => (150, 70),
        "valueLabel" => (150, 80),
        "kpiCard" => (170, 90),
        "trend" => (560, 240),
        "barChart" => (340, 220),
        "statusMatrix" => (340, 260),
        "alarmBadge" => (150, 90),
        // Kontrol widget'ları (setpoint/toggle vb.) küçük kartlardır.
        "toggle" or "commandToggle" or "pushButton" => (120, 90),
        "setpoint" or "slider" => (170, 90),
        _ => (150, 90),
    };
}
