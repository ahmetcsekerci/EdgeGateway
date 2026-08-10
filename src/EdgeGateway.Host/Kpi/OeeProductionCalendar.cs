using System.Globalization;

namespace EdgeGateway.Host.Kpi;

/// <summary>
/// Converts the site's recurring local shift schedule into unambiguous UTC
/// production intervals. Shift days refer to the local date on which the shift
/// starts, including shifts that finish after midnight.
/// </summary>
public sealed class OeeProductionCalendar
{
    private static readonly DayOfWeek[] AllDays = Enum.GetValues<DayOfWeek>();

    private readonly TimeZoneInfo _timeZone;
    private readonly IReadOnlyList<CompiledShift> _shifts;

    public OeeProductionCalendar(OeeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var timeZoneId = string.IsNullOrWhiteSpace(options.SiteTimeZone)
            ? TimeZoneInfo.Utc.Id
            : options.SiteTimeZone.Trim();
        try
        {
            _timeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        }
        catch (TimeZoneNotFoundException exception)
        {
            throw new InvalidOperationException(
                $"Oee:SiteTimeZone '{timeZoneId}' is not installed on this host.",
                exception);
        }
        catch (InvalidTimeZoneException exception)
        {
            throw new InvalidOperationException(
                $"Oee:SiteTimeZone '{timeZoneId}' is invalid.",
                exception);
        }

        _shifts = (options.Shifts ?? [])
            .Select((definition, index) => Compile(definition, index))
            .ToArray();
    }

    public string SiteTimeZone => _timeZone.Id;

    /// <summary>
    /// When no shift definitions are configured, the calendar deliberately
    /// retains the legacy continuous-production behavior.
    /// </summary>
    public bool HasConfiguredShifts => _shifts.Count > 0;

    public IReadOnlyList<OeeCalendarInterval> GetPlannedProductionIntervals(
        DateTimeOffset startUtc,
        DateTimeOffset endUtc)
    {
        ValidateRange(startUtc, endUtc);
        startUtc = startUtc.ToUniversalTime();
        endUtc = endUtc.ToUniversalTime();

        if (!HasConfiguredShifts)
        {
            return [new OeeCalendarInterval(startUtc, endUtc)];
        }

        return MergeIntervals(
            GetShiftOccurrences(startUtc, endUtc)
                .SelectMany(occurrence => occurrence.PlannedProductionIntervals)
                .Select(interval => Clip(interval, startUtc, endUtc))
                .Where(interval => interval is not null)
                .Select(interval => interval!));
    }

    public IReadOnlyList<OeeShiftOccurrence> GetShiftOccurrences(
        DateTimeOffset startUtc,
        DateTimeOffset endUtc)
    {
        ValidateRange(startUtc, endUtc);
        startUtc = startUtc.ToUniversalTime();
        endUtc = endUtc.ToUniversalTime();

        if (!HasConfiguredShifts)
        {
            return [];
        }

        // Shifts are limited to 24 wall-clock hours, so the preceding local
        // date is sufficient to find a shift crossing into the query window.
        var firstLocalDate = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(startUtc, _timeZone).Date).AddDays(-1);
        var lastLocalDate = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(endUtc, _timeZone).Date);
        var result = new List<OeeShiftOccurrence>();

        for (var date = firstLocalDate; date <= lastLocalDate; date = date.AddDays(1))
        {
            foreach (var shift in _shifts)
            {
                if (!shift.Days.Contains(date.DayOfWeek))
                {
                    continue;
                }

                var localShiftStart = date.ToDateTime(TimeOnly.MinValue).Add(shift.StartLocalTime);
                var localShiftEnd = localShiftStart.AddMinutes(shift.DurationMinutes);
                var shiftStartUtc = ResolveLocalBoundary(localShiftStart, isStart: true);
                var shiftEndUtc = ResolveLocalBoundary(localShiftEnd, isStart: false);
                if (shiftEndUtc <= startUtc || shiftStartUtc >= endUtc)
                {
                    continue;
                }

                var production = shift.Production.Count > 0
                    ? BuildIntervals(localShiftStart, shift.Production)
                    : new List<OeeCalendarInterval>
                    {
                        new(shiftStartUtc, shiftEndUtc),
                    };
                var breaks = BuildIntervals(localShiftStart, shift.Breaks);
                var planned = SubtractIntervals(production, breaks);

                result.Add(new OeeShiftOccurrence(
                    shift.Name,
                    date,
                    shiftStartUtc,
                    shiftEndUtc,
                    planned));
            }
        }

        return result
            .OrderBy(occurrence => occurrence.StartUtc)
            .ThenBy(occurrence => occurrence.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private CompiledShift Compile(OeeShiftDefinition definition, int index)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var key = $"Oee:Shifts:{index}";
        var name = string.IsNullOrWhiteSpace(definition.Name)
            ? $"Shift {index + 1}"
            : definition.Name.Trim();

        if (!TimeSpan.TryParse(definition.StartLocalTime, CultureInfo.InvariantCulture, out var start)
            || start < TimeSpan.Zero
            || start >= TimeSpan.FromDays(1))
        {
            throw new InvalidOperationException(
                $"{key}:StartLocalTime must be a local time from 00:00 through 23:59:59.");
        }

        if (definition.DurationMinutes is <= 0 or > 24 * 60)
        {
            throw new InvalidOperationException(
                $"{key}:DurationMinutes must be between 1 and 1440.");
        }

        var days = ParseDays(definition.DaysOfWeek, key);
        var production = CompileWindows(
            definition.PlannedProductionIntervals,
            definition.DurationMinutes,
            $"{key}:PlannedProductionIntervals");
        var breaks = CompileWindows(
            definition.PlannedBreaks,
            definition.DurationMinutes,
            $"{key}:PlannedBreaks");

        return new CompiledShift(
            name,
            start,
            definition.DurationMinutes,
            days,
            production,
            breaks);
    }

    private static HashSet<DayOfWeek> ParseDays(string[]? configuredDays, string key)
    {
        if (configuredDays is null || configuredDays.Length == 0)
        {
            return new HashSet<DayOfWeek>(AllDays);
        }

        var result = new HashSet<DayOfWeek>();
        foreach (var raw in configuredDays)
        {
            var day = raw?.Trim();
            if (string.IsNullOrWhiteSpace(day)
                || day.Any(character => !char.IsLetter(character))
                || !Enum.TryParse<DayOfWeek>(day, ignoreCase: true, out var parsed))
            {
                throw new InvalidOperationException(
                    $"{key}:DaysOfWeek contains invalid value '{raw}'. Use full English day names.");
            }

            result.Add(parsed);
        }

        return result;
    }

    private static IReadOnlyList<CompiledWindow> CompileWindows(
        OeeScheduleInterval[]? definitions,
        int shiftDurationMinutes,
        string key)
    {
        if (definitions is null || definitions.Length == 0)
        {
            return [];
        }

        var result = new List<CompiledWindow>(definitions.Length);
        for (var index = 0; index < definitions.Length; index++)
        {
            var definition = definitions[index]
                ?? throw new InvalidOperationException($"{key}:{index} cannot be null.");
            if (definition.StartOffsetMinutes < 0
                || definition.DurationMinutes <= 0
                || (long)definition.StartOffsetMinutes + definition.DurationMinutes > shiftDurationMinutes)
            {
                throw new InvalidOperationException(
                    $"{key}:{index} must have a non-negative start, a positive duration, " +
                    "and finish within the shift.");
            }

            result.Add(new CompiledWindow(
                definition.StartOffsetMinutes,
                definition.DurationMinutes));
        }

        return result;
    }

    private List<OeeCalendarInterval> BuildIntervals(
        DateTime localShiftStart,
        IReadOnlyList<CompiledWindow> windows)
    {
        return MergeIntervals(windows.Select(window =>
        {
            var localStart = localShiftStart.AddMinutes(window.StartOffsetMinutes);
            var localEnd = localStart.AddMinutes(window.DurationMinutes);
            return new OeeCalendarInterval(
                ResolveLocalBoundary(localStart, isStart: true),
                ResolveLocalBoundary(localEnd, isStart: false));
        })).ToList();
    }

    private DateTimeOffset ResolveLocalBoundary(DateTime local, bool isStart)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);

        // A wall-clock boundary inside the spring-forward gap does not exist.
        // Move it to the first valid minute so a bad local instant can never
        // crash the scheduler at the DST transition.
        var attempts = 0;
        while (_timeZone.IsInvalidTime(local) && attempts < 180)
        {
            local = local.AddMinutes(1);
            attempts++;
        }

        if (_timeZone.IsInvalidTime(local))
        {
            throw new InvalidOperationException(
                $"Could not resolve local OEE calendar boundary {local:O} in {_timeZone.Id}.");
        }

        if (_timeZone.IsAmbiguousTime(local))
        {
            var offsets = _timeZone.GetAmbiguousTimeOffsets(local);
            // Enclose the repeated hour: starts use the earlier UTC occurrence,
            // ends use the later UTC occurrence.
            var offset = isStart ? offsets.Max() : offsets.Min();
            return new DateTimeOffset(local, offset).ToUniversalTime();
        }

        var utc = TimeZoneInfo.ConvertTimeToUtc(local, _timeZone);
        return new DateTimeOffset(utc, TimeSpan.Zero);
    }

    private static IReadOnlyList<OeeCalendarInterval> SubtractIntervals(
        IEnumerable<OeeCalendarInterval> source,
        IEnumerable<OeeCalendarInterval> exclusions)
    {
        var remaining = MergeIntervals(source).ToList();
        foreach (var exclusion in MergeIntervals(exclusions))
        {
            var next = new List<OeeCalendarInterval>();
            foreach (var interval in remaining)
            {
                if (exclusion.EndUtc <= interval.StartUtc || exclusion.StartUtc >= interval.EndUtc)
                {
                    next.Add(interval);
                    continue;
                }

                if (exclusion.StartUtc > interval.StartUtc)
                {
                    next.Add(new OeeCalendarInterval(interval.StartUtc, exclusion.StartUtc));
                }

                if (exclusion.EndUtc < interval.EndUtc)
                {
                    next.Add(new OeeCalendarInterval(exclusion.EndUtc, interval.EndUtc));
                }
            }

            remaining = next;
        }

        return MergeIntervals(remaining);
    }

    private static IReadOnlyList<OeeCalendarInterval> MergeIntervals(
        IEnumerable<OeeCalendarInterval> intervals)
    {
        var ordered = intervals
            .Where(interval => interval.EndUtc > interval.StartUtc)
            .OrderBy(interval => interval.StartUtc)
            .ThenBy(interval => interval.EndUtc)
            .ToList();
        if (ordered.Count == 0)
        {
            return [];
        }

        var merged = new List<OeeCalendarInterval> { ordered[0] };
        for (var index = 1; index < ordered.Count; index++)
        {
            var previous = merged[^1];
            var current = ordered[index];
            if (current.StartUtc <= previous.EndUtc)
            {
                if (current.EndUtc > previous.EndUtc)
                {
                    merged[^1] = new OeeCalendarInterval(previous.StartUtc, current.EndUtc);
                }
            }
            else
            {
                merged.Add(current);
            }
        }

        return merged;
    }

    private static OeeCalendarInterval? Clip(
        OeeCalendarInterval interval,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc)
    {
        var start = interval.StartUtc < startUtc ? startUtc : interval.StartUtc;
        var end = interval.EndUtc > endUtc ? endUtc : interval.EndUtc;
        return end > start ? new OeeCalendarInterval(start, end) : null;
    }

    private static void ValidateRange(DateTimeOffset startUtc, DateTimeOffset endUtc)
    {
        if (endUtc <= startUtc)
        {
            throw new ArgumentException("Calendar window end must be later than its start.", nameof(endUtc));
        }
    }

    private sealed record CompiledShift(
        string Name,
        TimeSpan StartLocalTime,
        int DurationMinutes,
        HashSet<DayOfWeek> Days,
        IReadOnlyList<CompiledWindow> Production,
        IReadOnlyList<CompiledWindow> Breaks);

    private sealed record CompiledWindow(int StartOffsetMinutes, int DurationMinutes);
}

public sealed record OeeCalendarInterval(DateTimeOffset StartUtc, DateTimeOffset EndUtc)
{
    public TimeSpan Duration => EndUtc - StartUtc;
}

public sealed record OeeShiftOccurrence(
    string Name,
    DateOnly LocalScheduleDate,
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    IReadOnlyList<OeeCalendarInterval> PlannedProductionIntervals);
