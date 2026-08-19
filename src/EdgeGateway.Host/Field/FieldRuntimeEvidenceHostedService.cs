using System.Diagnostics;
using System.Globalization;
using EdgeGateway.Host.Deployment;

namespace EdgeGateway.Host.Field;

/// <summary>
/// Native-AOT-safe runtime evidence worker. The marker is intentionally plain text:
/// field readiness only needs durable existence for unclean-shutdown detection, while
/// clock discontinuity is held in the singleton state and exposed through the API.
/// </summary>
public sealed class FieldRuntimeEvidenceHostedService(
    IConfiguration configuration,
    FieldRuntimeGuardState state,
    ILogger<FieldRuntimeEvidenceHostedService> logger) : BackgroundService
{
    private string MarkerPath => Path.Combine(ReleaseStateBootstrap.ResolveStateRoot(configuration), "field-runtime-active.marker");

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        state.PreviousShutdownUnclean = File.Exists(MarkerPath);
        state.StartedAtUtc = DateTimeOffset.UtcNow;
        WriteMarker();
        if (state.PreviousShutdownUnclean)
            logger.LogWarning("Previous EdgeGateway runtime left an active marker; power loss, kill, or process crash is suspected.");
        return base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var previousWall = DateTimeOffset.UtcNow;
        var previousMono = Stopwatch.GetTimestamp();
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
                var wall = DateTimeOffset.UtcNow;
                var mono = Stopwatch.GetTimestamp();
                var monotonicElapsed = TimeSpan.FromSeconds((mono - previousMono) / (double)Stopwatch.Frequency);
                state.ObserveClockDiscontinuity(Math.Abs(((wall - previousWall) - monotonicElapsed).TotalSeconds));
                previousWall = wall;
                previousMono = mono;
                WriteMarker();
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal host shutdown.
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        try { if (File.Exists(MarkerPath)) File.Delete(MarkerPath); }
        catch (Exception ex) { logger.LogWarning(ex, "Clean-shutdown field runtime marker could not be removed."); }
    }

    private void WriteMarker()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(MarkerPath)!);
            var temp = MarkerPath + ".tmp";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                writer.WriteLine(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
                writer.WriteLine(state.StartedAtUtc.ToString("O", CultureInfo.InvariantCulture));
                writer.WriteLine(DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                writer.WriteLine(state.MaximumClockDiscontinuitySeconds.ToString("R", CultureInfo.InvariantCulture));
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, MarkerPath, overwrite: true);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Field runtime evidence marker could not be persisted.");
        }
    }
}
