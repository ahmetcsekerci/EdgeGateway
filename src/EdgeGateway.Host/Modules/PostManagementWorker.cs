using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EdgeGateway.Host.Modules;

/// <summary>
/// Defers construction and execution of runtime workers until Kestrel has
/// completed startup. The lightweight proxy is the only object constructed by
/// Host.StartAsync, keeping protocol/database/JIT work off the listener path.
/// </summary>
internal sealed class PostManagementWorker<TWorker>(
    IServiceProvider services,
    IHostApplicationLifetime lifetime) : BackgroundService
    where TWorker : BackgroundService
{
    private TWorker? _worker;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = lifetime.ApplicationStarted.Register(
            static state => ((TaskCompletionSource)state!).TrySetResult(), started);
        await started.Task.WaitAsync(stoppingToken);

        _worker = services.GetRequiredService<TWorker>();
        await _worker.StartAsync(stoppingToken);
        if (_worker.ExecuteTask is { } execution)
            await execution;
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_worker is not null)
            await _worker.StopAsync(cancellationToken);
        await base.StopAsync(cancellationToken);
    }
}

internal static class PostManagementWorkerServiceCollectionExtensions
{
    internal static IServiceCollection AddPostManagementWorker<TWorker>(this IServiceCollection services)
        where TWorker : BackgroundService
    {
        services.TryAddSingleton<TWorker>();
        services.AddHostedService<PostManagementWorker<TWorker>>();
        return services;
    }
}
