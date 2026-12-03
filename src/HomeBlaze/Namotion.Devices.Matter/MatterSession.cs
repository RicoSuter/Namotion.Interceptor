using Namotion.Matter;

namespace Namotion.Devices.Matter;

/// <summary>
/// One applied configuration: its two URLs, which belong together, and the connection made with them. Everything that
/// reads the border router and writes to the Matter server uses one session, so a dataset does not go to the server of
/// another applied configuration. Only two saves that overlap can combine a URL of each until the second one is applied.
/// Applying the configuration again replaces the session, also when the URLs stay the same.
/// </summary>
/// <param name="serverUrl">The URL of the Matter server.</param>
/// <param name="threadBorderRouterUrl">The URL of the Thread border router, or null or white space for none.</param>
/// <param name="replaced">
/// Canceled when the session is replaced. It is never disposed: it has no timer, and work that links to its token while
/// it is canceled and disposed could miss the cancellation.
/// </param>
internal sealed class MatterSession(string serverUrl, string? threadBorderRouterUrl, CancellationTokenSource replaced)
{
    private volatile IMatterController? _connection;

    /// <summary>Gets the URL of the Matter server.</summary>
    public string ServerUrl { get; } = serverUrl;

    /// <summary>Gets <see cref="ServerUrl"/>, or null when it cannot be used, see <see cref="ServerUrlError"/>.</summary>
    public Uri? ServerUri { get; } = MatterController.TryGetServerUrl(serverUrl, out var url, out _) ? url : null;

    /// <summary>Gets why <see cref="ServerUrl"/> cannot be used, or null when it can.</summary>
    public string? ServerUrlError { get; } = MatterController.GetServerUrlError(serverUrl);

    /// <summary>Gets the URL of the Thread border router, or null for none.</summary>
    public string? ThreadBorderRouterUrl { get; } = string.IsNullOrWhiteSpace(threadBorderRouterUrl) ? null : threadBorderRouterUrl;

    /// <summary>Gets the token that is canceled when the session is replaced. Work that links to it later is canceled at once.</summary>
    public CancellationToken Replaced => replaced.Token;

    /// <summary>Gets the connection, or null while not connected and once the session is replaced. Only the connection loop sets it.</summary>
    public IMatterController? Connection
    {
        get => replaced.IsCancellationRequested ? null : _connection;
        set => _connection = value;
    }

    /// <summary>Ends the work with this session. Call it without a lock, because it runs the callbacks of the canceled work.</summary>
    public void Replace() => replaced.Cancel();
}
