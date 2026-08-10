using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Kpi;

/// <summary>
/// ISO 22400 yaklaşımındaki boyutsuz A × P × Q hesabının saf matematik kısmı.
/// Veritabanı/sinyal yorumlama bu sınıfın dışında tutulduğu için referans
/// örneklerle doğrudan birim testine uygundur.
/// </summary>
public static class OeeCalculator
{
    public static OeeSnapshot Calculate(OeeCalculationInput input)
    {
        var plannedMinutes = Math.Max(0, input.PlannedProductionMinutes);
        var unknownMinutes = Math.Clamp(input.UnknownStateMinutes, 0, plannedMinutes);
        var evaluatedMinutes = Math.Max(0, plannedMinutes - unknownMinutes);
        var runMinutes = Math.Clamp(input.ActualRunMinutes, 0, evaluatedMinutes);
        var totalParts = Math.Max(0, input.TotalPartsProduced);
        var goodParts = Math.Clamp(input.GoodPartsProduced, 0, totalParts);
        var idealCycleSeconds = Math.Max(0, input.IdealCycleTimeSeconds);
        var theoreticalProductionSeconds = input.TheoreticalProductionTimeSeconds is >= 0
            ? input.TheoreticalProductionTimeSeconds.Value
            : idealCycleSeconds * totalParts;

        var availability = evaluatedMinutes > 0 ? runMinutes / evaluatedMinutes : 0;
        var performance = runMinutes > 0 && totalParts > 0 && theoreticalProductionSeconds > 0
            ? theoreticalProductionSeconds / (runMinutes * 60d)
            : 0;
        var quality = totalParts > 0 ? goodParts / (double)totalParts : 0;

        // Sayaç sıçramaları veya yanlış ideal çevrim ayarı OEE'yi %100'ün
        // üzerine taşımamalıdır. Ham veri uyarısı motor katmanında eklenir.
        availability = Math.Clamp(availability, 0, 1);
        performance = Math.Clamp(performance, 0, 1);
        quality = Math.Clamp(quality, 0, 1);

        return new OeeSnapshot
        {
            OeePercent = RoundPercent(availability * performance * quality),
            AvailabilityPercent = RoundPercent(availability),
            PerformancePercent = RoundPercent(performance),
            QualityPercent = RoundPercent(quality),
            PlannedProductionMinutes = Math.Round(plannedMinutes, 2),
            EvaluatedProductionMinutes = Math.Round(evaluatedMinutes, 2),
            UnknownStateMinutes = Math.Round(unknownMinutes, 2),
            DataCoveragePercent = plannedMinutes > 0
                ? RoundPercent(evaluatedMinutes / plannedMinutes)
                : 0,
            ActualRunMinutes = Math.Round(runMinutes, 2),
            DowntimeMinutes = Math.Round(Math.Max(0, evaluatedMinutes - runMinutes), 2),
            TotalPartsProduced = totalParts,
            DefectiveParts = totalParts - goodParts,
            IdealCycleTimeSeconds = Math.Round(idealCycleSeconds, 3),
            WindowStartUtc = input.WindowStartUtc.UtcDateTime,
            WindowEndUtc = input.WindowEndUtc.UtcDateTime,
            CalculatedAtUtc = DateTime.UtcNow,
        };
    }

    private static double RoundPercent(double ratio) => Math.Round(ratio * 100d, 2);
}

/// <summary>OEE formülünün birim ve işaretleri açık girdileri.</summary>
public sealed record OeeCalculationInput(
    DateTimeOffset WindowStartUtc,
    DateTimeOffset WindowEndUtc,
    double PlannedProductionMinutes,
    double ActualRunMinutes,
    int TotalPartsProduced,
    int GoodPartsProduced,
    double IdealCycleTimeSeconds,
    double UnknownStateMinutes = 0,
    double? TheoreticalProductionTimeSeconds = null);
