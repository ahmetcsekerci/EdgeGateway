using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Ai;

/// <summary>Bir etiketin süreçteki işlevsel rolü.</summary>
public enum TagRole
{
    /// <summary>Seviye / hacim (tank, silo, kuyu).</summary>
    Level,

    /// <summary>Dönen ekipman (pompa, fan, kompresör, motor).</summary>
    RotatingEquipment,

    /// <summary>Akış elemanı (vana, damper, kapak).</summary>
    Valve,

    /// <summary>Analog ölçüm (sıcaklık, basınç, debi, hız).</summary>
    Measurement,

    /// <summary>Güç / enerji (kW, kWh, akım, gerilim).</summary>
    Power,

    /// <summary>İkili durum (çalışıyor/durdu, açık/kapalı, arıza).</summary>
    DiscreteState,

    /// <summary>Alarm / arıza biti.</summary>
    Fault,

    /// <summary>Hesaplanan / türetilmiş değer.</summary>
    Calculated,

    /// <summary>Sınıflandırılamayan sayısal değer.</summary>
    Generic,
}

/// <summary>Sınıflandırılmış etiket.</summary>
public sealed class ClassifiedTag
{
    public required TagDefinition Tag { get; init; }
    public required TagRole Role { get; init; }

    /// <summary>Bu rolün süreç akışındaki sırası (soldan sağa yerleşim için).</summary>
    public int FlowOrder { get; init; }

    /// <summary>Sınıflandırmaya yol açan anahtar kelime (şeffaflık için).</summary>
    public string? Reason { get; init; }

    public string TagId => Tag.TagId;
    public string Display => string.IsNullOrWhiteSpace(Tag.Name) ? Tag.TagId : Tag.Name;
}

/// <summary>
/// Etiketleri ad / açıklama / birim / veri tipi ipuçlarından süreç rollerine
/// eşleyen kural tabanlı sınıflandırıcı.
///
/// LLM devre dışıyken (API anahtarı yok veya çağrı başarısız) düzen üretiminin
/// tamamı buna dayanır; bu yüzden kasıtlı olarak deterministik ve test edilebilirdir.
/// </summary>
public static class TagClassifier
{
    // Anahtar kelimeler → rol. Sıra ÖNEMLİ: daha spesifik olan önce denenir.
    private static readonly (string[] Keywords, TagRole Role, int FlowOrder)[] Rules =
    [
        (["level", "seviye", "tank", "silo", "vessel", "volume", "hacim", "depo"], TagRole.Level, 1),
        (["pump", "pompa", "motor", "fan", "blower", "compressor", "kompresor", "agitator", "mixer"], TagRole.RotatingEquipment, 2),
        (["valve", "vana", "damper", "gate", "actuator", "aktuator"], TagRole.Valve, 3),
        (["power", "guc", "kw", "kwh", "energy", "enerji", "current", "akim", "voltage", "gerilim", "amp", "watt"], TagRole.Power, 6),
        (["alarm", "fault", "arıza", "ariza", "trip", "error", "hata", "bad"], TagRole.Fault, 7),
        (["temp", "sicaklik", "pressure", "basinc", "flow", "debi", "speed", "hiz", "rpm", "torque", "ph", "density"], TagRole.Measurement, 4),
        (["status", "durum", "state", "mode", "running", "run", "start", "stop", "open", "close", "acik", "kapali"], TagRole.DiscreteState, 5),
    ];

    /// <summary>Seviye ima eden ad anahtar kelimeleri (birim yorumunu netleştirir).</summary>
    private static readonly string[] LevelKeywords =
        ["level", "seviye", "tank", "silo", "vessel", "volume", "hacim", "depo"];

    /// <summary>Etiketi rolüne göre sınıflandırır.</summary>
    public static ClassifiedTag Classify(TagDefinition tag)
    {
        // Hesaplanan etiketler her zaman kendi rolündedir.
        if (tag.IsCalculated)
        {
            return new ClassifiedTag { Tag = tag, Role = TagRole.Calculated, FlowOrder = 8, Reason = "isCalculated" };
        }

        var haystack = string.Join(' ',
            tag.TagId, tag.Name, tag.Description, tag.Unit).ToLowerInvariant();

        // ÖNCE BİRİM: birimler adlardan çok daha az belirsizdir.
        // "Motor Power Draw [kW]" bir ölçümdür, dönen ekipman sembolü değil;
        // ad anahtar kelimesi ("motor") tek başına yanıltır.
        var unitFirst = tag.Unit.Trim().ToLowerInvariant();
        var isLevelName = LevelKeywords.Any(k => haystack.Contains(k, StringComparison.Ordinal));

        var strongUnitRole = unitFirst switch
        {
            "kw" or "kwh" or "mw" or "w" or "a" or "v" or "va" or "kva" => TagRole.Power,
            "°c" or "°f" or "bar" or "psi" or "kpa" or "mpa" or "rpm"
                or "l/min" or "m3/h" or "hz" or "ph" => TagRole.Measurement,
            // Seviye birimleri yalnızca ad da seviye ima ediyorsa Level sayılır;
            // aksi halde "%" bir vana açıklığı da olabilir.
            "l" or "m3" or "gal" => TagRole.Level,
            _ => (TagRole?)null,
        };

        if (strongUnitRole is { } sur && !(sur == TagRole.Level && !isLevelName))
        {
            return new ClassifiedTag
            {
                Tag = tag,
                Role = sur,
                FlowOrder = sur == TagRole.Power ? 6 : sur == TagRole.Level ? 1 : 4,
                Reason = $"unit:{unitFirst}",
            };
        }

        foreach (var (keywords, role, order) in Rules)
        {
            foreach (var kw in keywords)
            {
                if (haystack.Contains(kw, StringComparison.Ordinal))
                {
                    return new ClassifiedTag { Tag = tag, Role = role, FlowOrder = order, Reason = kw };
                }
            }
        }

        // Birim tabanlı ikinci geçiş.
        var unit = tag.Unit.Trim().ToLowerInvariant();
        var byUnit = unit switch
        {
            "kw" or "kwh" or "w" or "mw" or "a" or "v" or "va" => TagRole.Power,
            "°c" or "c" or "°f" or "k" or "bar" or "psi" or "pa" or "kpa" or "l/min" or "m3/h" or "rpm" => TagRole.Measurement,
            "%" or "l" or "m3" or "m" => TagRole.Level,
            _ => (TagRole?)null,
        };
        if (byUnit is { } ur)
        {
            return new ClassifiedTag
            {
                Tag = tag,
                Role = ur,
                FlowOrder = ur == TagRole.Power ? 6 : ur == TagRole.Level ? 1 : 4,
                Reason = $"unit:{unit}",
            };
        }

        // Veri tipi tabanlı son geçiş: bool → ikili durum.
        var dataType = tag.DataType.Trim().ToLowerInvariant();
        if (dataType is "bool" or "boolean" or "bit")
        {
            return new ClassifiedTag { Tag = tag, Role = TagRole.DiscreteState, FlowOrder = 5, Reason = "dataType:bool" };
        }

        return new ClassifiedTag { Tag = tag, Role = TagRole.Generic, FlowOrder = 9, Reason = null };
    }

    /// <summary>Bir grup etiketi sınıflandırır ve süreç akış sırasına dizer.</summary>
    public static List<ClassifiedTag> ClassifyAll(IEnumerable<TagDefinition> tags) =>
        tags.Select(Classify)
            .OrderBy(c => c.FlowOrder)
            .ThenBy(c => c.Display, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>
    /// Odak moduna göre etiketleri süzer. <c>complete</c> HİÇBİR etiketi elemez
    /// (tam kapsama sözleşmesi); <c>critical</c> yalnızca fiziksel ekipmanı
    /// (tank/pompa/vana + kilit basınç/sıcaklık enstrümanları); <c>power</c>
    /// enerji/güç, hesaplanan ve trend/KPI'ya uygun ölçüm etiketlerini bırakır.
    /// </summary>
    public static List<ClassifiedTag> ApplyFocus(List<ClassifiedTag> tags, string focusMode) => focusMode switch
    {
        AiFocusModes.CriticalProcess => tags
            .Where(t => t.Role is TagRole.Level or TagRole.RotatingEquipment
                              or TagRole.Valve or TagRole.Measurement)
            .ToList(),

        AiFocusModes.PowerAnalytics => tags
            .Where(t => t.Role is TagRole.Power or TagRole.Calculated or TagRole.Measurement)
            .ToList(),

        _ => tags,
    };

    /// <summary>SCADA süreç ekranı için rol → widget tipi eşlemesi.</summary>
    public static string ToScadaWidget(TagRole role) => role switch
    {
        TagRole.Level => "tank",
        TagRole.RotatingEquipment => "pump",
        TagRole.Valve => "valve",
        TagRole.Measurement => "gauge",
        TagRole.Power => "gauge",
        TagRole.DiscreteState => "multistate",
        TagRole.Fault => "indicator",
        TagRole.Calculated => "valueLabel",
        _ => "valueLabel",
    };

    /// <summary>Yönetici panosu için rol → widget tipi eşlemesi.</summary>
    public static string ToDashboardWidget(TagRole role) => role switch
    {
        TagRole.Power => "kpiCard",
        TagRole.Calculated => "kpiCard",
        TagRole.Measurement => "dial",
        TagRole.Level => "dial",
        TagRole.Fault => "indicator",
        TagRole.DiscreteState => "multistate",
        _ => "kpiCard",
    };

    /// <summary>Rol için makul bir ölçek üst sınırı tahmin eder.</summary>
    public static double SuggestMax(ClassifiedTag c)
    {
        var unit = c.Tag.Unit.Trim().ToLowerInvariant();
        if (unit == "%") return 100;

        return c.Role switch
        {
            TagRole.DiscreteState or TagRole.Fault => 1,
            TagRole.Level => 100,
            TagRole.Measurement => 1000,
            TagRole.Power => 1000,
            // opc-plc sayaçları binlere çıkar; kırpılmış gösterge yerine geniş ölçek.
            _ => 5000,
        };
    }

    /// <summary>Rol için varsayılan renk.</summary>
    public static string SuggestColor(TagRole role) => role switch
    {
        TagRole.Level => "#22d3ee",
        TagRole.RotatingEquipment => "#22c55e",
        TagRole.Valve => "#a855f7",
        TagRole.Measurement => "#f59e0b",
        TagRole.Power => "#eab308",
        TagRole.DiscreteState => "#3b82f6",
        TagRole.Fault => "#ef4444",
        TagRole.Calculated => "#ec4899",
        _ => "#94a3b8",
    };

    /// <summary>Rol grubuna okunabilir sayfa adı üretir.</summary>
    public static string PageNameFor(IEnumerable<ClassifiedTag> group, int pageNumber)
    {
        var roles = group.Select(g => g.Role).Distinct().ToList();

        if (roles.Any(r => r is TagRole.Level or TagRole.RotatingEquipment or TagRole.Valve))
            return "Main Process & Equipment";
        if (roles.All(r => r is TagRole.Power or TagRole.Calculated))
            return "Power & Analytics";
        if (roles.All(r => r is TagRole.Fault or TagRole.DiscreteState))
            return "Diagnostics & Status";
        if (roles.All(r => r == TagRole.Measurement))
            return "Instrumentation";

        return $"Auxiliary Systems {pageNumber}";
    }
}
