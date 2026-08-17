using System.Collections.Concurrent;

namespace EdgeGateway.Host.Reporting;

/// <summary>
/// Polling Cronos scheduler with database-backed atomic claims. The execution gate
/// keeps HA leadership concerns optional and external to this module.
/// </summary>
public sealed class ReportSchedulerService : BackgroundService
{
    private readonly ReportingRepository _repository;
    private readonly ReportGenerationService _generationService;
    private readonly IReportExecutionGate _executionGate;
    private readonly ReportingOptions _options;
    private readonly ILogger<ReportSchedulerService> _logger;
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _activeRuns = new();

    public ReportSchedulerService(
        ReportingRepository repository,
        ReportGenerationService generationService,
        IReportExecutionGate executionGate,
        ReportingOptions options,
        ILogger<ReportSchedulerService> logger)
    {
        _repository = repository;
        _generationService = generationService;
        _executionGate = executionGate;
        _options = options;
        _logger = logger;
    }

    public bool CancelSchedule(string scheduleId)
    {
        if (!_activeRuns.TryGetValue(scheduleId, out var cancellation)) return false;
        cancellation.Cancel();
        return true;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(1000, stoppingToken);
        var pollInterval = TimeSpan.FromSeconds(Math.Clamp(_options.SchedulerPollSeconds, 1, 300));
        var claimLease = TimeSpan.FromMinutes(Math.Clamp(_options.ClaimLeaseMinutes, 1, 24 * 60));

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!await _executionGate.CanExecuteAsync(stoppingToken))
                {
                    await Task.Delay(pollInterval, stoppingToken);
                    continue;
                }

                await _repository.InitializeAsync(stoppingToken);

                var claimed = await _repository.TryClaimDueScheduleAsync(
                    DateTimeOffset.UtcNow,
                    claimLease,
                    stoppingToken);
                if (claimed is null)
                {
                    await Task.Delay(pollInterval, stoppingToken);
                    continue;
                }

                await ExecuteClaimAsync(claimed, claimLease, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Scheduled report polling failed; retrying.");
                try
                {
                    await Task.Delay(pollInterval, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        foreach (var active in _activeRuns.Values) active.Cancel();
        await base.StopAsync(cancellationToken);
    }

    private async Task ExecuteClaimAsync(
        ReportScheduleRecord schedule,
        TimeSpan claimLease,
        CancellationToken stoppingToken)
    {
        if (string.IsNullOrWhiteSpace(schedule.ClaimToken)) return;

        using var runCancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        if (!_activeRuns.TryAdd(schedule.Id, runCancellation))
        {
            await _repository.ReleaseClaimAsync(schedule.Id, schedule.ClaimToken, stoppingToken);
            return;
        }

        using var heartbeatCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            stoppingToken,
            runCancellation.Token);
        Task? heartbeat = null;

        try
        {
            if (!await _repository.IsClaimOwnedAsync(
                    schedule.Id,
                    schedule.ClaimToken,
                    runCancellation.Token))
            {
                _logger.LogInformation(
                    "Scheduled report {ScheduleId} claim was invalidated before execution.",
                    schedule.Id);
                return;
            }

            heartbeat = MaintainLeaseAsync(
                schedule.Id,
                schedule.ClaimToken,
                claimLease,
                runCancellation,
                heartbeatCancellation.Token);

            var log = await _generationService.GenerateAsync(new ReportGenerationCommand
            {
                ScheduleId = schedule.Id,
                ReportType = schedule.ReportType,
                Formats = new List<string>(schedule.Formats),
                WindowHours = schedule.WindowHours,
                Recipients = new List<string>(schedule.Recipients),
            }, runCancellation.Token);

            _logger.LogInformation(
                "Scheduled report {ScheduleId} completed with status {Status} (log {LogId}).",
                schedule.Id,
                log.Status,
                log.Id);
        }
        catch (OperationCanceledException) when (runCancellation.IsCancellationRequested)
        {
            _logger.LogInformation("Scheduled report {ScheduleId} was cancelled before logging began.", schedule.Id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Scheduled report {ScheduleId} failed before completion.", schedule.Id);
        }
        finally
        {
            heartbeatCancellation.Cancel();
            if (heartbeat is not null)
            {
                try
                {
                    await heartbeat;
                }
                catch (OperationCanceledException) when (heartbeatCancellation.IsCancellationRequested)
                {
                    // Normal completion/cancellation path.
                }
            }

            _activeRuns.TryRemove(schedule.Id, out _);
            using var finalizeCancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try
            {
                if (stoppingToken.IsCancellationRequested
                    || !await _executionGate.CanExecuteAsync(finalizeCancellation.Token))
                {
                    // Keep the original due timestamp so a new leader/process retries
                    // this interrupted occurrence after the lease is released.
                    await _repository.ReleaseClaimAsync(
                        schedule.Id,
                        schedule.ClaimToken,
                        finalizeCancellation.Token);
                }
                else
                {
                    var completed = DateTimeOffset.UtcNow;
                    DateTimeOffset? next = null;
                    if (ReportRequestValidator.TryGetNextOccurrence(
                            schedule.CronExpression,
                            schedule.TimeZoneId,
                            completed,
                            out _,
                            out _,
                            out var calculated,
                            out var error))
                    {
                        next = calculated;
                    }
                    else
                    {
                        _logger.LogError(
                            "Schedule {ScheduleId} can no longer calculate a next run and will be disabled: {Error}",
                            schedule.Id,
                            error);
                    }

                    await _repository.CompleteClaimAsync(
                        schedule.Id,
                        schedule.ClaimToken,
                        completed,
                        next,
                        finalizeCancellation.Token);
                }
            }
            catch (Exception ex)
            {
                // The lease remains the final safety net if shutdown/database I/O
                // prevents explicit release or completion.
                _logger.LogError(ex, "Could not finalize claim for report schedule {ScheduleId}.", schedule.Id);
            }
        }
    }

    private async Task MaintainLeaseAsync(
        string scheduleId,
        string claimToken,
        TimeSpan claimLease,
        CancellationTokenSource runCancellation,
        CancellationToken cancellationToken)
    {
        var heartbeatSeconds = Math.Clamp(claimLease.TotalSeconds / 3, 5, 60);
        var heartbeatInterval = TimeSpan.FromSeconds(heartbeatSeconds);

        while (!cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(heartbeatInterval, cancellationToken);
            try
            {
                var renewed = await _repository.RenewClaimAsync(
                    scheduleId,
                    claimToken,
                    DateTimeOffset.UtcNow.Add(claimLease),
                    cancellationToken);
                if (renewed) continue;

                _logger.LogWarning(
                    "Scheduled report {ScheduleId} lost its database claim; cancelling to prevent duplicate delivery.",
                    scheduleId);
                runCancellation.Cancel();
                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Could not renew claim for report schedule {ScheduleId}; cancelling defensively.",
                    scheduleId);
                runCancellation.Cancel();
                return;
            }
        }
    }
}
