namespace EdgeGateway.Host.Workers;

public sealed class SyncOptions
{
    public const string SectionName = "Sync";

    public bool Enabled { get; set; }
    public string? Target { get; set; }
    public string? BearerToken { get; set; }
    public int MaxAttempts { get; set; } = 3;
    public int IntervalSeconds { get; set; } = 60;
}
