using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EdgeGateway.Host.Modules;

/// <summary>
/// Non-generic hosted coordinator for runtime workers. A single lightweight
/// hosted service reaches its first await on the listener-critical path; worker
/// construction and generic lifecycle code run only after a real liveness
/// response has released <see cref="ManagementPlaneStartup"/>.
/// </summary>
internal sealed class PostManagementWorkerCoordinator(
    IEnumerable<IPostManagementWorkerRegistration> registrations) : BackgroundService
{
    private readonly IReadOnlyList<IPostManagementWorkerRegistration> _registrations = registrations.ToList();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await ManagementPlaneStartup.WaitAsync(stoppingToken);
        await Task.WhenAll(_registrations.Select(registration => registration.RunAsync(stoppingToken)));
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await Task.WhenAll(_registrations.Select(registration => registration.StopAsync(cancellationToken)));
        await base.StopAsync(cancellationToken);
    }
}

internal interface IPostManagementWorkerRegistration
{
    Task RunAsync(CancellationToken cancellationToken);
    Task StopAsync(CancellationToken cancellationToken);
}

internal sealed class PostManagementWorkerRegistration<TWorker>(IServiceProvider services)
    : IPostManagementWorkerRegistration where TWorker : BackgroundService
{
    private TWorker? _worker;

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        _worker = services.GetRequiredService<TWorker>();
        await _worker.StartAsync(cancellationToken);
        if (_worker.ExecuteTask is { } execution) await execution;
    }

    public Task StopAsync(CancellationToken cancellationToken) =>
        _worker?.StopAsync(cancellationToken) ?? Task.CompletedTask;
}

internal static class PostManagementWorkerServiceCollectionExtensions
{
    internal static IServiceCollection AddPostManagementWorker<TWorker>(this IServiceCollection services)
        where TWorker : BackgroundService
    {
        services.TryAddSingleton<TWorker>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<
            IPostManagementWorkerRegistration, PostManagementWorkerRegistration<TWorker>>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, PostManagementWorkerCoordinator>());
        return services;
    }
}
