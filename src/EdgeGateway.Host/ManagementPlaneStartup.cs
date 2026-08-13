namespace EdgeGateway.Host;

/// <summary>
/// Holds runtime/equipment workers behind the host's explicit management-plane
/// boundary. ApplicationStarted is raised only after Kestrel has bound its
/// listeners, so unavailable field equipment can never compete with HTTP startup.
/// </summary>
internal static class ManagementPlaneStartup
{
    private static readonly TaskCompletionSource Started =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal static void MarkAvailable() => Started.TrySetResult();

    internal static Task WaitAsync(CancellationToken cancellationToken) =>
        Started.Task.WaitAsync(cancellationToken);
}
