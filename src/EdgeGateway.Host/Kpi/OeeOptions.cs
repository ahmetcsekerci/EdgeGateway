namespace EdgeGateway.Host.Kpi;

/// <summary>OEE sinyal eşlemesi ve veri tazelik sınırları.</summary>
public sealed class OeeOptions
{
    public const string SectionName = "Oee";

    /// <summary>
    /// IANA or Windows time-zone identifier used to turn recurring local shift
    /// times into UTC instants. UTC preserves legacy behavior when omitted.
    /// </summary>
    public string SiteTimeZone { get; set; } = "UTC";

    /// <summary>
    /// Recurring production shifts. An empty array retains the legacy behavior
    /// in which the complete requested range is planned production time.
    /// </summary>
    public OeeShiftDefinition[] Shifts { get; set; } = [];

    public string[] MachineStateTagIds { get; set; } = ["machine_state", "running_status", "Plant.Line.Running"];
    public string[] TotalPartsTagIds { get; set; } = ["total_parts", "parts_counter", "Plant.Line.TotalParts"];
    public string[] GoodPartsTagIds { get; set; } = ["good_parts", "pass_count", "Plant.Line.GoodParts"];
    public string[] DefectivePartsTagIds { get; set; } = ["defective_parts", "reject_count", "scrap_count", "Plant.Line.RejectParts"];
    public string[] IdealCycleTimeTagIds { get; set; } = ["ideal_cycle_time_sec", "Plant.Line.IdealCycleSeconds"];

    /// <summary>İdeal çevrim sinyali yoksa kullanılan mühendislik değeri.</summary>
    public double DefaultIdealCycleTimeSeconds { get; set; } = 60;

    /// <summary>
    /// Çalışıyor sinyalinin bu süreden uzun süre yenilenmemesi halinde kalan
    /// aralık çalışıyor kabul edilmez. Bu, kopmuş PLC'nin %100 availability
    /// üretmesini engeller.
    /// </summary>
    public double StateStaleAfterSeconds { get; set; } = 300;

    /// <summary>
    /// Absolute drop smaller than this value is treated as counter jitter, not a
    /// reset. The previous high-water mark is retained for the next sample.
    /// </summary>
    public double CounterResetMinimumDrop { get; set; } = 10;

    /// <summary>Fractional drop required to recognize a reset away from zero.</summary>
    public double CounterResetDropRatio { get; set; } = 0.5;

    /// <summary>A decreased counter at or below this value is considered reset.</summary>
    public double CounterResetNearZero { get; set; } = 5;
}

/// <summary>
/// A recurring shift in site-local wall-clock time. DaysOfWeek identify the
/// day on which a shift starts, even when its duration crosses midnight.
/// </summary>
public sealed class OeeShiftDefinition
{
    public string Name { get; set; } = string.Empty;
    public string StartLocalTime { get; set; } = "00:00";
    public int DurationMinutes { get; set; } = 480;
    public string[] DaysOfWeek { get; set; } = [];

    /// <summary>
    /// Optional production windows relative to shift start. When empty, the
    /// whole shift is planned before PlannedBreaks are subtracted.
    /// </summary>
    public OeeScheduleInterval[] PlannedProductionIntervals { get; set; } = [];

    /// <summary>Non-production breaks relative to shift start.</summary>
    public OeeScheduleInterval[] PlannedBreaks { get; set; } = [];
}

/// <summary>A wall-clock interval expressed as minutes from shift start.</summary>
public sealed class OeeScheduleInterval
{
    public string Name { get; set; } = string.Empty;
    public int StartOffsetMinutes { get; set; }
    public int DurationMinutes { get; set; }
}
