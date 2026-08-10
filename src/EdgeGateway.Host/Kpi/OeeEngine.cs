using System.Data.Common;
using System.Globalization;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.Extensions.Options;

namespace EdgeGateway.Host.Kpi;

/// <summary>
/// Zaman damgalı üretim sinyallerini ISO 22400 tarzı A × P × Q girdilerine
/// dönüştüren OEE motoru. Örnek sayısını süre olarak kullanmaz; makine durumunu
/// zaman ekseni üzerinde entegre eder ve sayaç sıfırlamalarını hesaba katar.
/// </summary>
public sealed class OeeEngine : IOeeEngine, IOeeSnapshotProvider
{
    private readonly ISqliteConnectionFactory _connectionFactory;
    private readonly OeeOptions _options;
    private readonly OeeProductionCalendar _productionCalendar;
    private volatile OeeSnapshot? _lastSnapshot;

    public OeeEngine(
        ISqliteConnectionFactory connectionFactory,
        IOptions<OeeOptions> options)
    {
        _connectionFactory = connectionFactory;
        _options = options.Value;
        _productionCalendar = new OeeProductionCalendar(_options);
    }

    public OeeSnapshot? LastSnapshot => _lastSnapshot;

    public Task<OeeSnapshot> CalculateAsync(
        double windowHours = 8,
        CancellationToken ct = default)
    {
        if (!double.IsFinite(windowHours) || windowHours <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(windowHours));
        }

        var end = DateTimeOffset.UtcNow;
        return CalculateRangeAsync(end.AddHours(-windowHours), end, ct);
    }

    public async Task<OeeSnapshot> CalculateRangeAsync(
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        CancellationToken ct = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        using var transaction = connection.BeginTransaction(deferred: true);
        var snapshot = await CalculateRangeAsync(
            connection,
            transaction,
            startUtc,
            endUtc,
            includeDowntimeBreakdown: true,
            ct);
        transaction.Commit();

        _lastSnapshot = snapshot;
        return snapshot;
    }

    public async Task<OeeSnapshot> CalculateRangeAsync(
        DbConnection connection,
        DbTransaction transaction,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        bool includeDowntimeBreakdown,
        CancellationToken cancellationToken = default)
    {
        var results = await CalculateRangesAsync(
            connection,
            transaction,
            [new OeeSnapshotRequest(startUtc, endUtc, includeDowntimeBreakdown)],
            cancellationToken);
        return results[0];
    }

    public async Task<IReadOnlyList<OeeSnapshot>> CalculateRangesAsync(
        DbConnection connection,
        DbTransaction transaction,
        IReadOnlyList<OeeSnapshotRequest> requests,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(requests);
        if (!ReferenceEquals(transaction.Connection, connection))
        {
            throw new ArgumentException(
                "The OEE transaction must belong to the supplied connection.",
                nameof(transaction));
        }

        if (requests.Count == 0)
        {
            return [];
        }

        var normalized = requests.Select(request =>
        {
            var start = request.StartUtc.ToUniversalTime();
            var end = request.EndUtc.ToUniversalTime();
            if (end <= start)
            {
                throw new ArgumentException(
                    "OEE window end must be later than its start.",
                    nameof(requests));
            }

            return new OeeSnapshotRequest(start, end, request.IncludeDowntimeBreakdown);
        }).ToArray();
        var loadStart = normalized.Min(request => request.StartUtc);
        var loadEnd = normalized.Max(request => request.EndUtc);
        var signals = await LoadSignalSnapshotAsync(
            connection,
            transaction,
            loadStart,
            loadEnd,
            cancellationToken);

        var result = new List<OeeSnapshot>(normalized.Length);
        foreach (var request in normalized)
        {
            result.Add(await CalculateLoadedRangeAsync(
                connection,
                transaction,
                request.StartUtc,
                request.EndUtc,
                request.IncludeDowntimeBreakdown,
                signals,
                cancellationToken));
        }

        return result;
    }

    private async Task<OeeSnapshot> CalculateLoadedRangeAsync(
        DbConnection connection,
        DbTransaction transaction,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        bool includeDowntimeBreakdown,
        OeeSignalSnapshot signals,
        CancellationToken cancellationToken)
    {
        if (endUtc <= startUtc)
        {
            throw new ArgumentException("OEE window end must be later than its start.", nameof(endUtc));
        }

        var plannedIntervals = _productionCalendar
            .GetPlannedProductionIntervals(startUtc, endUtc)
            .Select(interval => new TimeInterval(interval.StartUtc, interval.EndUtc))
            .ToList();
        var plannedMinutes = plannedIntervals.Sum(interval => interval.Duration.TotalMinutes);

        var selectedState = SliceSignalSeries(signals.State, startUtc, endUtc);
        var runIntervals = IntersectIntervals(
            BuildRunIntervals(selectedState, startUtc, endUtc),
            plannedIntervals);
        var knownStateIntervals = IntersectIntervals(
            BuildKnownStateIntervals(selectedState, startUtc, endUtc),
            plannedIntervals);
        var unknownStateIntervals = SubtractIntervals(plannedIntervals, knownStateIntervals);
        var downtimeIntervals = SubtractIntervals(knownStateIntervals, runIntervals);
        var runMinutes = runIntervals.Sum(interval => interval.Duration.TotalMinutes);
        var unknownMinutes = unknownStateIntervals.Sum(interval => interval.Duration.TotalMinutes);

        var totalSeries = SliceSignalSeries(signals.TotalParts, startUtc, endUtc);
        var totalCounter = CalculateCounterDeltaWithinIntervals(
            totalSeries,
            plannedIntervals,
            _options.CounterResetMinimumDrop,
            _options.CounterResetDropRatio,
            _options.CounterResetNearZero);
        var totalParts = ToCount(totalCounter.Delta);

        var goodSeries = SliceSignalSeries(signals.GoodParts, startUtc, endUtc);
        var defectSeries = SliceSignalSeries(signals.DefectiveParts, startUtc, endUtc);

        var warnings = new List<string>();
        if (plannedIntervals.Count == 0)
        {
            warnings.Add(
                $"The selected window contains no planned production in the configured " +
                $"{_productionCalendar.SiteTimeZone} site calendar.");
        }
        else if (selectedState.Count == 0)
        {
            warnings.Add("Machine-state signal is missing; availability is unavailable and data coverage is 0%.");
        }
        else if (unknownMinutes > 0.01)
        {
            warnings.Add(
                $"Machine-state telemetry is unknown for {unknownMinutes:0.##} minutes; " +
                "those minutes are excluded from Availability and downtime Pareto calculations.");
        }

        if (plannedIntervals.Count > 0 && !totalCounter.HasSamplePair)
        {
            warnings.Add("Production counter has fewer than two samples during planned production intervals.");
        }

        var goodCounter = CalculateCounterDeltaWithinIntervals(
            goodSeries,
            plannedIntervals,
            _options.CounterResetMinimumDrop,
            _options.CounterResetDropRatio,
            _options.CounterResetNearZero);
        var defectCounter = CalculateCounterDeltaWithinIntervals(
            defectSeries,
            plannedIntervals,
            _options.CounterResetMinimumDrop,
            _options.CounterResetDropRatio,
            _options.CounterResetNearZero);

        int goodParts;
        if (goodCounter.HasSamplePair)
        {
            goodParts = ToCount(goodCounter.Delta);
        }
        else if (defectCounter.HasSamplePair)
        {
            var defects = ToCount(defectCounter.Delta);
            goodParts = Math.Max(0, totalParts - defects);
        }
        else
        {
            // Birçok sahada yalnızca toplam sayaç bulunur. Bu durumda üretimi
            // kaybetmek yerine kaliteyi tahmini %100 kabul eder, fakat görünür
            // bir veri uyarısı ekleriz.
            goodParts = totalParts;
            if (totalParts > 0)
            {
                warnings.Add("No good/reject counter was available; quality assumes all produced parts were good.");
            }
        }

        if (goodParts > totalParts)
        {
            warnings.Add("Good-parts delta exceeded total-parts delta and was clamped.");
            goodParts = totalParts;
        }

        var idealSeries = SliceSignalSeries(signals.IdealCycle, startUtc, endUtc);
        var idealSummary = CalculateIdealCycleSummary(
            totalCounter.Increments,
            idealSeries,
            _options.DefaultIdealCycleTimeSeconds,
            totalParts);
        var idealCycleSeconds = idealSummary.WeightedCycleSeconds;
        if (idealSeries.All(s => s.Value <= 0))
        {
            warnings.Add($"Ideal-cycle signal is missing; configured default {idealCycleSeconds:0.###} s is used.");
        }

        var rawPerformance = runMinutes > 0
            ? idealSummary.TheoreticalProductionSeconds / (runMinutes * 60d)
            : 0;
        if (rawPerformance > 1.000001)
        {
            warnings.Add("Calculated performance exceeded 100% and was clamped; verify ideal cycle time and counters.");
        }

        var snapshot = OeeCalculator.Calculate(new OeeCalculationInput(
            startUtc,
            endUtc,
            plannedMinutes,
            runMinutes,
            totalParts,
            goodParts,
            idealCycleSeconds,
            unknownMinutes,
            idealSummary.TheoreticalProductionSeconds));

        if (includeDowntimeBreakdown)
        {
            snapshot.DowntimeBreakdown = await LoadDowntimeBreakdownAsync(
                connection,
                transaction,
                startUtc,
                endUtc,
                downtimeIntervals,
                cancellationToken);
        }
        snapshot.DataWarnings = warnings;
        return snapshot;
    }

    private async Task<OeeSignalSnapshot> LoadSignalSnapshotAsync(
        DbConnection connection,
        DbTransaction transaction,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        CancellationToken cancellationToken)
    {
        var state = SelectBestSignal(
            await LoadSamplesAsync(
                connection,
                transaction,
                _options.MachineStateTagIds,
                startUtc,
                endUtc,
                includePriorSample: true,
                cancellationToken),
            startUtc);
        var total = SelectBestSignal(
            await LoadSamplesAsync(
                connection,
                transaction,
                _options.TotalPartsTagIds,
                startUtc,
                endUtc,
                includePriorSample: true,
                cancellationToken),
            startUtc);
        var good = SelectBestSignal(
            await LoadSamplesAsync(
                connection,
                transaction,
                _options.GoodPartsTagIds,
                startUtc,
                endUtc,
                includePriorSample: true,
                cancellationToken),
            startUtc);
        var defective = SelectBestSignal(
            await LoadSamplesAsync(
                connection,
                transaction,
                _options.DefectivePartsTagIds,
                startUtc,
                endUtc,
                includePriorSample: true,
                cancellationToken),
            startUtc);
        var ideal = SelectBestSignal(
            await LoadSamplesAsync(
                connection,
                transaction,
                _options.IdealCycleTimeTagIds,
                startUtc,
                endUtc,
                includePriorSample: true,
                cancellationToken),
            startUtc);

        return new OeeSignalSnapshot(state, total, good, defective, ideal);
    }

    private static List<SignalSample> SliceSignalSeries(
        IReadOnlyList<SignalSample> series,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc)
    {
        if (series.Count == 0)
        {
            return [];
        }

        var firstAfterStart = UpperBound(series, startUtc);
        var firstAfterEnd = UpperBound(series, endUtc);
        var result = new List<SignalSample>(
            Math.Max(0, firstAfterEnd - firstAfterStart) + (firstAfterStart > 0 ? 1 : 0));
        if (firstAfterStart > 0)
        {
            result.Add(series[firstAfterStart - 1]);
        }

        for (var index = firstAfterStart; index < firstAfterEnd; index++)
        {
            result.Add(series[index]);
        }

        return result;
    }

    private static int UpperBound(IReadOnlyList<SignalSample> series, DateTimeOffset timestampUtc)
    {
        var lower = 0;
        var upper = series.Count;
        while (lower < upper)
        {
            var middle = lower + ((upper - lower) / 2);
            if (series[middle].TimestampUtc <= timestampUtc)
            {
                lower = middle + 1;
            }
            else
            {
                upper = middle;
            }
        }

        return lower;
    }

    public async Task<Dictionary<string, double>> GetDowntimeBreakdownAsync(
        double windowHours = 24,
        CancellationToken ct = default)
    {
        var snapshot = await CalculateAsync(windowHours, ct);
        return new Dictionary<string, double>(snapshot.DowntimeBreakdown, StringComparer.OrdinalIgnoreCase);
    }

    public async Task<OeeDashboardSnapshot> GetDashboardAsync(
        double windowHours = 24,
        double shiftHours = 8,
        CancellationToken ct = default)
    {
        if (!double.IsFinite(windowHours) || windowHours <= 0
            || !double.IsFinite(shiftHours) || shiftHours <= 0 || shiftHours > windowHours)
        {
            throw new ArgumentOutOfRangeException(nameof(windowHours));
        }

        var shiftCount = (int)Math.Ceiling(windowHours / shiftHours);
        if (shiftCount > 31)
        {
            throw new ArgumentOutOfRangeException(nameof(shiftHours), "At most 31 shift buckets can be requested.");
        }

        var endUtc = DateTimeOffset.UtcNow;
        var startUtc = endUtc.AddHours(-windowHours);
        var current = await CalculateRangeAsync(startUtc, endUtc, ct);

        var shifts = new List<OeeShiftSnapshot>();
        if (_productionCalendar.HasConfiguredShifts)
        {
            var occurrences = _productionCalendar
                .GetShiftOccurrences(startUtc, endUtc)
                .Where(occurrence => occurrence.StartUtc >= startUtc && occurrence.StartUtc < endUtc)
                .TakeLast(31)
                .ToList();

            // A very short dashboard window can start inside an existing shift.
            // Include that shift when no configured boundary falls in the range.
            if (occurrences.Count == 0)
            {
                occurrences = _productionCalendar
                    .GetShiftOccurrences(startUtc, endUtc)
                    .TakeLast(1)
                    .ToList();
            }

            foreach (var occurrence in occurrences)
            {
                var shiftStart = occurrence.StartUtc < startUtc ? startUtc : occurrence.StartUtc;
                var shiftEnd = occurrence.EndUtc > endUtc ? endUtc : occurrence.EndUtc;
                if (shiftEnd <= shiftStart)
                {
                    continue;
                }

                var item = await CalculateRangeAsync(shiftStart, shiftEnd, ct);
                shifts.Add(CreateShiftSnapshot(
                    $"{occurrence.Name} · {occurrence.LocalScheduleDate:yyyy-MM-dd}",
                    item));
            }
        }
        else
        {
            shifts.Capacity = shiftCount;
            for (var index = 0; index < shiftCount; index++)
            {
                var shiftStart = startUtc.AddHours(index * shiftHours);
                var shiftEnd = shiftStart.AddHours(shiftHours);
                if (shiftEnd > endUtc)
                {
                    shiftEnd = endUtc;
                }

                var item = await CalculateRangeAsync(shiftStart, shiftEnd, ct);
                shifts.Add(CreateShiftSnapshot($"Shift {index + 1}", item));
            }
        }

        // Vardiya hesapları LastSnapshot'ı değiştirdi; canlı üst kartın bütün
        // pencere değerini temsil etmesi için yeniden asıl anlık görüntüye ayarla.
        _lastSnapshot = current;

        var totalDowntime = current.DowntimeBreakdown.Values.Sum();
        var pareto = current.DowntimeBreakdown
            .OrderByDescending(pair => pair.Value)
            .Select(pair => new DowntimeParetoItem
            {
                Reason = pair.Key,
                Minutes = Math.Round(pair.Value, 2),
                Percentage = totalDowntime > 0
                    ? Math.Round(pair.Value / totalDowntime * 100d, 2)
                    : 0,
            })
            .ToList();

        return new OeeDashboardSnapshot
        {
            Current = current,
            DowntimePareto = pareto,
            Shifts = shifts,
            UsesConfiguredShiftSchedule = _productionCalendar.HasConfiguredShifts,
            SiteTimeZone = _productionCalendar.SiteTimeZone,
        };
    }

    private static OeeShiftSnapshot CreateShiftSnapshot(string name, OeeSnapshot item) => new()
    {
        ShiftName = name,
        StartUtc = item.WindowStartUtc,
        EndUtc = item.WindowEndUtc,
        OeePercent = item.OeePercent,
        AvailabilityPercent = item.AvailabilityPercent,
        PerformancePercent = item.PerformancePercent,
        QualityPercent = item.QualityPercent,
        PlannedProductionMinutes = item.PlannedProductionMinutes,
        EvaluatedProductionMinutes = item.EvaluatedProductionMinutes,
        UnknownStateMinutes = item.UnknownStateMinutes,
        DataCoveragePercent = item.DataCoveragePercent,
        TotalPartsProduced = item.TotalPartsProduced,
        DefectiveParts = item.DefectiveParts,
        DowntimeMinutes = item.DowntimeMinutes,
    };

    private List<TimeInterval> BuildRunIntervals(
        IReadOnlyList<SignalSample> samples,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc) =>
        BuildFreshStateIntervals(samples, startUtc, endUtc, sample => sample.Value >= 0.5);

    private List<TimeInterval> BuildKnownStateIntervals(
        IReadOnlyList<SignalSample> samples,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc) =>
        BuildFreshStateIntervals(samples, startUtc, endUtc, _ => true);

    private List<TimeInterval> BuildFreshStateIntervals(
        IReadOnlyList<SignalSample> samples,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        Func<SignalSample, bool> include)
    {
        if (samples.Count == 0)
        {
            return new List<TimeInterval>();
        }

        var staleAfter = TimeSpan.FromSeconds(Math.Max(1, _options.StateStaleAfterSeconds));
        var intervals = new List<TimeInterval>();
        for (var index = 0; index < samples.Count; index++)
        {
            var sample = samples[index];
            if (sample.TimestampUtc >= endUtc)
            {
                break;
            }

            var segmentStart = sample.TimestampUtc < startUtc ? startUtc : sample.TimestampUtc;
            var nextTimestamp = index + 1 < samples.Count ? samples[index + 1].TimestampUtc : endUtc;
            var segmentEnd = nextTimestamp < endUtc ? nextTimestamp : endUtc;
            var freshnessEnd = sample.TimestampUtc.Add(staleAfter);
            if (segmentEnd > freshnessEnd)
            {
                segmentEnd = freshnessEnd;
            }

            if (include(sample) && segmentEnd > segmentStart)
            {
                intervals.Add(new TimeInterval(segmentStart, segmentEnd));
            }
        }

        return MergeIntervals(intervals);
    }

    internal static double CalculateCounterDelta(
        IReadOnlyList<SignalSample> samples,
        double resetMinimumDrop = 10,
        double resetDropRatio = 0.5,
        double resetNearZero = 5) =>
        CalculateCounterIncrements(
            samples,
            resetMinimumDrop,
            resetDropRatio,
            resetNearZero).Sum(increment => increment.Delta);

    private static CounterDeltaSummary CalculateCounterDeltaWithinIntervals(
        IReadOnlyList<SignalSample> samples,
        IReadOnlyList<TimeInterval> plannedIntervals,
        double resetMinimumDrop,
        double resetDropRatio,
        double resetNearZero)
    {
        if (samples.Count == 0 || plannedIntervals.Count == 0)
        {
            return new CounterDeltaSummary(0, false, []);
        }

        var hasSamplePair = false;
        var increments = new List<CounterIncrement>();
        var sampleIndex = 0;
        SignalSample? prior = null;
        foreach (var interval in MergeIntervals(plannedIntervals))
        {
            while (sampleIndex < samples.Count
                && samples[sampleIndex].TimestampUtc <= interval.StartUtc)
            {
                prior = samples[sampleIndex];
                sampleIndex++;
            }

            var slice = new List<SignalSample>();
            if (prior is not null)
            {
                slice.Add(prior);
            }

            while (sampleIndex < samples.Count
                && samples[sampleIndex].TimestampUtc <= interval.EndUtc)
            {
                var sample = samples[sampleIndex];
                if (sample.TimestampUtc > interval.StartUtc)
                {
                    slice.Add(sample);
                }
                prior = sample;
                sampleIndex++;
            }

            if (slice.Count < 2)
            {
                continue;
            }

            hasSamplePair = true;
            increments.AddRange(CalculateCounterIncrements(
                    slice,
                    resetMinimumDrop,
                    resetDropRatio,
                    resetNearZero)
                .Select(increment => increment.StartTimestampUtc < interval.StartUtc
                    ? increment with { StartTimestampUtc = interval.StartUtc }
                    : increment));
        }

        return new CounterDeltaSummary(
            increments.Sum(increment => increment.Delta),
            hasSamplePair,
            increments);
    }

    private static List<CounterIncrement> CalculateCounterIncrements(
        IReadOnlyList<SignalSample> samples,
        double resetMinimumDrop,
        double resetDropRatio,
        double resetNearZero)
    {
        var result = new List<CounterIncrement>();
        if (samples.Count < 2)
        {
            return result;
        }

        var previous = Math.Max(0, samples[0].Value);
        var previousTimestamp = samples[0].TimestampUtc;
        for (var index = 1; index < samples.Count; index++)
        {
            var sample = samples[index];
            var current = Math.Max(0, sample.Value);
            if (current >= previous)
            {
                var increase = current - previous;
                if (increase > 0)
                {
                    result.Add(new CounterIncrement(previousTimestamp, sample.TimestampUtc, increase));
                }
                previous = current;
                previousTimestamp = sample.TimestampUtc;
                continue;
            }

            var drop = previous - current;
            var resetThreshold = Math.Max(
                Math.Max(0, resetMinimumDrop),
                previous * Math.Clamp(resetDropRatio, 0, 1));
            var nearZeroThreshold = Math.Max(
                1,
                Math.Min(
                    Math.Max(0, resetMinimumDrop),
                    previous * Math.Clamp(resetDropRatio, 0, 1)));
            var isNearZeroReset = current <= Math.Max(0, resetNearZero)
                && previous > Math.Max(0, resetNearZero)
                && drop >= nearZeroThreshold;
            if (isNearZeroReset || drop >= resetThreshold)
            {
                if (current > 0)
                {
                    result.Add(new CounterIncrement(sample.TimestampUtc, sample.TimestampUtc, current));
                }
                previous = current;
                previousTimestamp = sample.TimestampUtc;
            }
            // Jitter retains the previous high-water mark, matching
            // CalculateCounterDelta exactly.
        }

        return result;
    }

    private static IdealCycleSummary CalculateIdealCycleSummary(
        IReadOnlyList<CounterIncrement> increments,
        IReadOnlyList<SignalSample> idealSeries,
        double defaultIdealCycleSeconds,
        int roundedTotalParts)
    {
        var fallback = Math.Max(0.001, defaultIdealCycleSeconds);
        var orderedIdeal = idealSeries
            .Where(sample => sample.Value > 0)
            .OrderBy(sample => sample.TimestampUtc)
            .ToList();
        var orderedIncrements = increments
            .Where(increment => increment.Delta > 0)
            .OrderBy(increment => increment.EndTimestampUtc)
            .ToList();

        double theoreticalSeconds = 0;
        foreach (var increment in orderedIncrements)
        {
            var durationSeconds = (increment.EndTimestampUtc - increment.StartTimestampUtc).TotalSeconds;
            if (durationSeconds <= 0)
            {
                var instantaneousCycle = orderedIdeal
                    .LastOrDefault(sample => sample.TimestampUtc <= increment.EndTimestampUtc)?.Value
                    ?? fallback;
                theoreticalSeconds += increment.Delta * instantaneousCycle;
                continue;
            }

            var cursor = increment.StartTimestampUtc;
            var effectiveCycle = orderedIdeal
                .LastOrDefault(sample => sample.TimestampUtc <= cursor)?.Value
                ?? fallback;
            double theoreticalCapacity = 0;
            foreach (var change in orderedIdeal.Where(sample =>
                         sample.TimestampUtc > increment.StartTimestampUtc
                         && sample.TimestampUtc < increment.EndTimestampUtc))
            {
                theoreticalCapacity += (change.TimestampUtc - cursor).TotalSeconds / effectiveCycle;
                cursor = change.TimestampUtc;
                effectiveCycle = change.Value;
            }

            theoreticalCapacity += (increment.EndTimestampUtc - cursor).TotalSeconds / effectiveCycle;
            var intervalWeightedCycle = theoreticalCapacity > 0
                ? durationSeconds / theoreticalCapacity
                : fallback;
            theoreticalSeconds += increment.Delta * intervalWeightedCycle;
        }

        var rawParts = orderedIncrements.Sum(increment => increment.Delta);
        var weightedCycle = rawParts > 0
            ? theoreticalSeconds / rawParts
            : orderedIdeal.LastOrDefault()?.Value ?? fallback;

        // OEE reports integer part counts. Preserve the weighted recipe mix but
        // scale theoretical time to the same rounded count used by Quality.
        if (rawParts > 0 && roundedTotalParts > 0)
        {
            theoreticalSeconds *= roundedTotalParts / rawParts;
        }
        else
        {
            theoreticalSeconds = 0;
        }

        return new IdealCycleSummary(weightedCycle, theoreticalSeconds);
    }

    internal static int ToCount(double value) =>
        (int)Math.Clamp(Math.Round(value, MidpointRounding.AwayFromZero), 0, int.MaxValue);

    internal static List<SignalSample> SelectBestSignal(
        IReadOnlyList<SignalSample> samples,
        DateTimeOffset startUtc)
    {
        return samples
            .GroupBy(sample => sample.TagId, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(group => group.Count(sample => sample.TimestampUtc >= startUtc))
            .ThenByDescending(group => group.Count())
            .Select(group => group.OrderBy(sample => sample.TimestampUtc).ToList())
            .FirstOrDefault() ?? new List<SignalSample>();
    }

    internal static async Task<List<SignalSample>> LoadSamplesAsync(
        DbConnection connection,
        DbTransaction transaction,
        IReadOnlyList<string> tagIds,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        bool includePriorSample,
        CancellationToken ct)
    {
        var normalized = tagIds
            .Where(tag => !string.IsNullOrWhiteSpace(tag))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (normalized.Length == 0)
        {
            return new List<SignalSample>();
        }

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        var names = new List<string>(normalized.Length);
        for (var index = 0; index < normalized.Length; index++)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = $"@Tag{index}";
            parameter.Value = normalized[index];
            command.Parameters.Add(parameter);
            names.Add(parameter.ParameterName);
        }

        AddParameter(command, "@Start", startUtc.ToString("O", CultureInfo.InvariantCulture));
        AddParameter(command, "@End", endUtc.ToString("O", CultureInfo.InvariantCulture));
        var inClause = string.Join(", ", names);
        var priorSql = includePriorSample
            ? $"""
              UNION ALL
              SELECT prior.TagId, prior.Timestamp, prior.Value, julianday(prior.Timestamp) AS SortTime
              FROM SensorData prior
              WHERE prior.rowid = (
                    SELECT previous.rowid
                    FROM SensorData previous
                    WHERE previous.TagId = prior.TagId
                      AND previous.Quality = 0
                      AND julianday(previous.Timestamp) <= julianday(@Start)
                    ORDER BY julianday(previous.Timestamp) DESC
                    LIMIT 1
                )
                AND prior.TagId IN ({inClause})
              """
            : string.Empty;

        command.CommandText = $"""
            SELECT TagId, Timestamp, Value, julianday(Timestamp) AS SortTime
            FROM SensorData
            WHERE TagId IN ({inClause})
              AND Quality = 0
              AND julianday(Timestamp) > julianday(@Start)
              AND julianday(Timestamp) <= julianday(@End)
            {priorSql}
            ORDER BY TagId, SortTime;
            """;

        var result = new List<SignalSample>();
        using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            if (!TryParseTimestamp(reader.GetString(1), out var timestamp))
            {
                continue;
            }

            result.Add(new SignalSample(reader.GetString(0), timestamp, reader.GetDouble(2)));
        }

        return result;
    }

    private static List<TimeInterval> IntersectIntervals(
        IReadOnlyList<TimeInterval> left,
        IReadOnlyList<TimeInterval> right)
    {
        var first = MergeIntervals(left);
        var second = MergeIntervals(right);
        var result = new List<TimeInterval>();
        var leftIndex = 0;
        var rightIndex = 0;

        while (leftIndex < first.Count && rightIndex < second.Count)
        {
            var start = first[leftIndex].StartUtc > second[rightIndex].StartUtc
                ? first[leftIndex].StartUtc
                : second[rightIndex].StartUtc;
            var end = first[leftIndex].EndUtc < second[rightIndex].EndUtc
                ? first[leftIndex].EndUtc
                : second[rightIndex].EndUtc;
            if (end > start)
            {
                result.Add(new TimeInterval(start, end));
            }

            if (first[leftIndex].EndUtc <= second[rightIndex].EndUtc)
            {
                leftIndex++;
            }
            else
            {
                rightIndex++;
            }
        }

        return result;
    }

    private static List<TimeInterval> SubtractIntervals(
        IReadOnlyList<TimeInterval> source,
        IReadOnlyList<TimeInterval> exclusions)
    {
        var remaining = MergeIntervals(source);
        foreach (var exclusion in MergeIntervals(exclusions))
        {
            var next = new List<TimeInterval>();
            foreach (var interval in remaining)
            {
                if (exclusion.EndUtc <= interval.StartUtc || exclusion.StartUtc >= interval.EndUtc)
                {
                    next.Add(interval);
                    continue;
                }

                if (exclusion.StartUtc > interval.StartUtc)
                {
                    next.Add(new TimeInterval(interval.StartUtc, exclusion.StartUtc));
                }

                if (exclusion.EndUtc < interval.EndUtc)
                {
                    next.Add(new TimeInterval(exclusion.EndUtc, interval.EndUtc));
                }
            }

            remaining = next;
        }

        return MergeIntervals(remaining);
    }

    private static async Task<Dictionary<string, double>> LoadDowntimeBreakdownAsync(
        DbConnection connection,
        DbTransaction transaction,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        IReadOnlyList<TimeInterval> downtimeIntervals,
        CancellationToken ct)
    {
        if (downtimeIntervals.Count == 0)
        {
            return new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        }

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT rule_name, severity, triggered_at, cleared_at
            FROM alarm_events
            WHERE julianday(triggered_at) < julianday(@End)
              AND (cleared_at IS NULL OR julianday(cleared_at) > julianday(@Start))
            ORDER BY julianday(triggered_at);
            """;
        AddParameter(command, "@Start", startUtc.ToString("O", CultureInfo.InvariantCulture));
        AddParameter(command, "@End", endUtc.ToString("O", CultureInfo.InvariantCulture));

        var alarms = new List<AlarmInterval>();
        using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            if (!TryParseTimestamp(reader.GetString(2), out var triggered))
            {
                continue;
            }

            var cleared = endUtc;
            if (!reader.IsDBNull(3) && TryParseTimestamp(reader.GetString(3), out var parsedCleared))
            {
                cleared = parsedCleared;
            }

            var clippedStart = triggered < startUtc ? startUtc : triggered;
            var clippedEnd = cleared > endUtc ? endUtc : cleared;
            if (clippedEnd <= clippedStart)
            {
                continue;
            }

            var reason = reader.IsDBNull(0) || string.IsNullOrWhiteSpace(reader.GetString(0))
                ? "Unclassified alarm"
                : reader.GetString(0);
            var severity = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
            alarms.Add(new AlarmInterval(reason, severity, clippedStart, clippedEnd));
        }

        // Attribute each slice of machine downtime exactly once. If multiple
        // alarms overlap, the highest-severity (then earliest) event wins. This
        // makes Pareto totals equal measured downtime instead of double-counting.
        var result = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var downtime in downtimeIntervals)
        {
            var overlapping = alarms
                .Where(alarm => alarm.StartUtc < downtime.EndUtc && alarm.EndUtc > downtime.StartUtc)
                .ToList();
            var boundaries = new List<DateTimeOffset> { downtime.StartUtc, downtime.EndUtc };
            foreach (var alarm in overlapping)
            {
                boundaries.Add(alarm.StartUtc < downtime.StartUtc ? downtime.StartUtc : alarm.StartUtc);
                boundaries.Add(alarm.EndUtc > downtime.EndUtc ? downtime.EndUtc : alarm.EndUtc);
            }

            boundaries = boundaries.Distinct().OrderBy(value => value).ToList();
            for (var index = 0; index < boundaries.Count - 1; index++)
            {
                var segmentStart = boundaries[index];
                var segmentEnd = boundaries[index + 1];
                if (segmentEnd <= segmentStart)
                {
                    continue;
                }

                var selected = overlapping
                    .Where(alarm => alarm.StartUtc < segmentEnd && alarm.EndUtc > segmentStart)
                    .OrderByDescending(alarm => SeverityPriority(alarm.Severity))
                    .ThenBy(alarm => alarm.StartUtc)
                    .ThenBy(alarm => alarm.Reason, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();
                var reason = selected?.Reason ?? "Unclassified downtime";
                result[reason] = result.GetValueOrDefault(reason)
                    + (segmentEnd - segmentStart).TotalMinutes;
            }
        }

        return result.ToDictionary(
            pair => pair.Key,
            pair => Math.Round(Math.Max(0, pair.Value), 2),
            StringComparer.OrdinalIgnoreCase);
    }

    private static List<TimeInterval> MergeIntervals(IEnumerable<TimeInterval> intervals)
    {
        var ordered = intervals
            .Where(interval => interval.EndUtc > interval.StartUtc)
            .OrderBy(interval => interval.StartUtc)
            .ThenBy(interval => interval.EndUtc)
            .ToList();
        if (ordered.Count == 0)
        {
            return new List<TimeInterval>();
        }

        var merged = new List<TimeInterval> { ordered[0] };
        for (var index = 1; index < ordered.Count; index++)
        {
            var current = ordered[index];
            var previous = merged[^1];
            if (current.StartUtc <= previous.EndUtc)
            {
                if (current.EndUtc > previous.EndUtc)
                {
                    merged[^1] = new TimeInterval(previous.StartUtc, current.EndUtc);
                }
            }
            else
            {
                merged.Add(current);
            }
        }

        return merged;
    }

    private static int SeverityPriority(string severity) => severity.Trim().ToLowerInvariant() switch
    {
        "safety" => 4,
        "critical" => 3,
        "warning" => 2,
        "info" or "information" => 1,
        _ => 0,
    };

    private static bool TryParseTimestamp(string raw, out DateTimeOffset timestamp) =>
        DateTimeOffset.TryParse(
            raw,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out timestamp);

    private static void AddParameter(DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    internal sealed record SignalSample(string TagId, DateTimeOffset TimestampUtc, double Value);
    private sealed record CounterIncrement(
        DateTimeOffset StartTimestampUtc,
        DateTimeOffset EndTimestampUtc,
        double Delta);
    private sealed record CounterDeltaSummary(
        double Delta,
        bool HasSamplePair,
        IReadOnlyList<CounterIncrement> Increments);
    private sealed record IdealCycleSummary(
        double WeightedCycleSeconds,
        double TheoreticalProductionSeconds);
    private sealed record OeeSignalSnapshot(
        IReadOnlyList<SignalSample> State,
        IReadOnlyList<SignalSample> TotalParts,
        IReadOnlyList<SignalSample> GoodParts,
        IReadOnlyList<SignalSample> DefectiveParts,
        IReadOnlyList<SignalSample> IdealCycle);
    private sealed record TimeInterval(DateTimeOffset StartUtc, DateTimeOffset EndUtc)
    {
        public TimeSpan Duration => EndUtc - StartUtc;
    }

    private sealed record AlarmInterval(
        string Reason,
        string Severity,
        DateTimeOffset StartUtc,
        DateTimeOffset EndUtc);
}
