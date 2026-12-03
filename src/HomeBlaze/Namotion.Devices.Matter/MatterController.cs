using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Net.WebSockets;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Devices;
using HomeBlaze.Abstractions.Networking;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Attributes;
using Namotion.Matter;

namespace Namotion.Devices.Matter;

/// <summary>
/// Controls Matter devices through a matterjs-server: keeps the connection, mirrors the commissioned nodes and their
/// devices and applies the server's events in order.
/// </summary>
[Category("Integrations")]
[Description("Controls Matter devices through a matterjs-server")]
[DisplayName("Matter controller")]
[SubjectIcon("Hub")]
[SingleInstance]
[InterceptorSubject]
public partial class MatterController : BackgroundService,
    IConfigurable,
    IMonitoredService,
    IHubDevice,
    IConnectionState,
    ITitleProvider,
    IIconProvider
{
    /// <summary>The default <see cref="ServerUrl"/>: the socket in the storage folder that the compose profile mounts.</summary>
    public const string DefaultServerUrl = "unix://" + DefaultSocketPath;

    // Kept apart from the scheme, which Sonar S1075 would otherwise report as a hard-coded URI.
    private const string DefaultSocketPath = "/data/Matter/Server/matter.sock";

    /// <summary>The default <see cref="RetryInterval"/>, in seconds.</summary>
    public const int DefaultRetryIntervalSeconds = 30;

    // The longest wait that SemaphoreSlim.WaitAsync accepts, about 24.8 days.
    private static readonly TimeSpan MaxRetryInterval = TimeSpan.FromMilliseconds(int.MaxValue);

    private readonly ILogger<MatterController> _logger;
    private readonly MatterEventApplier _applier;
    private readonly Lock _sessionLock = new();
    private readonly Lock _threadDatasetLock = new();

    // Released by ApplyConfigurationAsync, so a retry wait or a configuration error ends early.
    private readonly SemaphoreSlim _configurationChanged = new(0, 1);

    // Replaced under _sessionLock, at the start and by each apply. Both loops read it, never the URL properties.
    private volatile MatterSession _session = new(DefaultServerUrl, null, new CancellationTokenSource());

    public MatterController(ILogger<MatterController> logger)
    {
        _logger = logger;
        _applier = new MatterEventApplier(this, logger);
        ThreadBorderRouterMonitor = new ThreadBorderRouterMonitor(this, logger);
        ServerUrl = DefaultServerUrl;
        RetryInterval = TimeSpan.FromSeconds(DefaultRetryIntervalSeconds);
        Nodes = [];
    }

    /// <summary>Gets or sets the server URL: <c>unix:///path/to/socket</c> or <c>ws://host:5580/ws</c>.</summary>
    [Configuration]
    public partial string ServerUrl { get; set; }

    /// <summary>Gets or sets how long to wait before connecting again after the connection failed or was lost.</summary>
    [Configuration]
    public partial TimeSpan RetryInterval { get; set; }

    /// <summary>
    /// Gets or sets the REST API of the OpenThread Border Router, <c>unix:///path/to/socket</c> or <c>http://host:8081</c>,
    /// or null for none. The controller then creates the border router's network when there is none and passes its
    /// dataset to the server, so the dataset cannot be set by hand.
    /// </summary>
    [Configuration]
    public partial string? ThreadBorderRouterUrl { get; set; }

    /// <summary>Gets the commissioned nodes by node ID.</summary>
    [State]
    public partial Dictionary<ulong, MatterNode> Nodes { get; internal set; }

    /// <inheritdoc />
    [State]
    public partial bool IsConnected { get; internal set; }

    /// <inheritdoc />
    [State]
    public partial ServiceStatus Status { get; internal set; }

    /// <inheritdoc />
    [State]
    public partial string? StatusMessage { get; internal set; }

    /// <summary>Gets the server and Matter SDK version, or null while not connected.</summary>
    [State(Position = 400)]
    public partial string? ServerVersion { get; internal set; }

    /// <summary>Gets whether the server can commission over Bluetooth, or null while not connected.</summary>
    [State(Position = 401)]
    public partial bool? IsBluetoothEnabled { get; internal set; }

    /// <summary>Gets whether Wi-Fi credentials for commissioning are set, or null while not connected.</summary>
    [State(Position = 402)]
    public partial bool? AreWifiCredentialsSet { get; internal set; }

    /// <summary>Gets whether a Thread dataset for commissioning is set, or null while not connected.</summary>
    [State(Position = 403)]
    public partial bool? IsThreadDatasetSet { get; internal set; }

    /// <summary>Gets the state of the Thread border router, or null while it is not configured or not reachable.</summary>
    [State(Position = 404)]
    public partial ThreadBorderRouterState? ThreadState { get; internal set; }

    /// <summary>Gets the name of the border router's Thread network, or null without one.</summary>
    [State(Position = 405)]
    public partial string? ThreadNetworkName { get; internal set; }

    /// <summary>Gets the firmware version of the border router's Thread stick, or null when it is not known.</summary>
    [State(Position = 406)]
    public partial string? ThreadFirmware { get; internal set; }

    /// <summary>Gets what is wrong with the Thread border router in plain words, or null.</summary>
    [State(Position = 407)]
    public partial string? ThreadProblem { get; internal set; }

    /// <summary>Gets whether <see cref="ThreadBorderRouterUrl"/> is set, so the dataset comes from the border router.</summary>
    [Derived]
    public bool HasThreadBorderRouter => !string.IsNullOrWhiteSpace(ThreadBorderRouterUrl);

    [Derived]
    public string? Title => "Matter";

    [Derived]
    public string IconName => IsConnected ? "Hub" : "LinkOff";

    [Derived]
    public string? IconColor => IsConnected ? "Success" : null;

    /// <summary>
    /// Gets why a <see cref="ServerUrl"/> cannot be used, or null when it can: a <c>ws://</c> or <c>wss://</c> URL, or a
    /// socket by its absolute path, <c>unix:///path/to/socket</c>.
    /// </summary>
    public static string? GetServerUrlError(string? serverUrl)
    {
        TryGetServerUrl(serverUrl, out _, out var error);
        return error;
    }

    /// <summary>
    /// Gets why a <see cref="ThreadBorderRouterUrl"/> cannot be used, or null when it can or is empty: a socket by its
    /// absolute path, <c>unix:///path/to/socket</c>, or an <c>http://</c> or <c>https://</c> address without a path, user,
    /// query or fragment.
    /// </summary>
    public static string? GetThreadBorderRouterUrlError(string? url)
        => string.IsNullOrWhiteSpace(url) || TryGetThreadBorderRouterUrl(url, out _)
            ? null
            : "Enter a unix:///path, http://host:port or https://host URL, or leave it empty.";

    /// <summary>Parses a <see cref="ThreadBorderRouterUrl"/>; returns false when it cannot be used, see <see cref="GetThreadBorderRouterUrlError"/>.</summary>
    internal static bool TryGetThreadBorderRouterUrl(string? text, [NotNullWhen(true)] out Uri? url)
    {
        if (Uri.TryCreate(text, UriKind.Absolute, out url) && url is { UserInfo: "", Query: "", Fragment: "" } &&
            (IsSocketUrl(url) || IsHttpAddress(url)))
        {
            return true;
        }

        url = null;
        return false;
    }

    private static bool IsHttpAddress(Uri url) => url.Scheme is "http" or "https" && url.AbsolutePath == "/";

    /// <summary>Parses a <see cref="ServerUrl"/>; returns false with the reason when it cannot be used, see <see cref="GetServerUrlError"/>.</summary>
    internal static bool TryGetServerUrl(string? serverUrl, [NotNullWhen(true)] out Uri? url, [NotNullWhen(false)] out string? error)
    {
        if (!Uri.TryCreate(serverUrl, UriKind.Absolute, out url) || url.Scheme is not ("unix" or "ws" or "wss"))
        {
            error = "Enter a unix://, ws:// or wss:// URL.";
        }
        else if (url.Scheme == "unix" && !IsSocketUrl(url))
        {
            error = "Enter the socket as an absolute path: unix:///path/to/socket.";
        }
        else
        {
            error = null;
            return true;
        }

        url = null;
        return false;
    }

    /// <summary>
    /// Gets whether a URL names a Unix domain socket by its absolute path, <c>unix:///path/to/socket</c>: without a host,
    /// which <c>unix://folder/socket</c> would read as one, and with a path that is not the root or a folder.
    /// </summary>
    internal static bool IsSocketUrl(Uri url)
    {
        if (!url.IsAbsoluteUri || url.Scheme != "unix" || url.Host.Length > 0)
        {
            return false;
        }

        var path = url.LocalPath;
        return path.Length > 1 && path[0] == '/' && path[^1] != '/';
    }

    /// <summary>Commissions a device with its QR code payload (<c>MT:...</c>) or manual pairing code; the node then appears in <see cref="Nodes"/>.</summary>
    /// <exception cref="InvalidOperationException">The controller is not connected, its connection ended, the device cannot be commissioned yet, or commissioning failed.</exception>
    [Operation(Title = "Commission device", Description = "Adds a Matter device with its QR code payload (MT:...) or its manual pairing code.")]
    public async Task CommissionDeviceAsync(string code, CancellationToken cancellationToken)
    {
        var plan = await PlanCommissioningAsync(code, cancellationToken);
        if (plan.Problem is { } problem)
        {
            throw new InvalidOperationException(problem);
        }

        await CommissionAsync(code, plan.NetworkOnly, cancellationToken);
    }

    /// <summary>
    /// Commissions a device; the node then appears in <see cref="Nodes"/>. Canceling only stops waiting. With a border
    /// router, a device that is not found on the network gets the dataset of HomeBlaze's Thread entry.
    /// </summary>
    /// <returns>The node ID of the commissioned device.</returns>
    /// <exception cref="InvalidOperationException">
    /// The controller is not connected, its connection ended, the border router's dataset was not passed to the server
    /// yet, or commissioning failed; the message says why in plain words.
    /// </exception>
    public async Task<ulong> CommissionAsync(string code, bool networkOnly, CancellationToken cancellationToken)
    {
        var session = _session;
        string? threadDatasetId = null;
        try
        {
            return (await RequestAsync(session, connection =>
            {
                threadDatasetId = GetThreadDatasetId(session, connection, networkOnly);
                return connection.CommissionAsync(code, networkOnly, threadDatasetId, cancellationToken);
            }, " The device can still appear in the list.")).NodeId;
        }
        catch (MatterException exception) when (threadDatasetId is not null && exception.ErrorCode == MatterErrorCode.InvalidArguments &&
            exception.Message.Contains("thread_dataset_id", StringComparison.Ordinal))
        {
            // Another client removed the entry; the check writes it again.
            ThreadBorderRouterMonitor.RequestCheck();
            throw new InvalidOperationException("HomeBlaze's Thread entry is no longer on the Matter server. Try again in a moment.", exception);
        }
        catch (MatterException exception)
        {
            throw CreateCommissioningException(exception);
        }
    }

    /// <summary>Decodes a QR code payload or manual pairing code without contacting the device and plans its commissioning.</summary>
    /// <exception cref="InvalidOperationException">The controller is not connected, its connection ended, or the code is not valid.</exception>
    public async Task<MatterCommissioningPlan> PlanCommissioningAsync(string code, CancellationToken cancellationToken)
    {
        try
        {
            var session = _session;
            return await RequestAsync(session, async connection => MatterCommissioning.Plan(
                await connection.ParseOnboardingPayloadAsync(code, cancellationToken), connection.ServerInfo,
                HasThreadDataset(session, connection), session.ThreadBorderRouterUrl is null ? null : GetThreadEntryProblem(session, connection)));
        }
        catch (MatterException exception)
        {
            throw CreateCommissioningException(exception);
        }
    }

    /// <summary>Sets the Wi-Fi credentials the server sends to Wi-Fi devices; HomeBlaze does not store them.</summary>
    /// <exception cref="InvalidOperationException">The controller is not connected, or its connection ended.</exception>
    public Task SetWifiCredentialsAsync(string ssid, string password, CancellationToken cancellationToken)
        => RequestAsync(connection => connection.SetWifiCredentialsAsync(ssid, password, cancellationToken));

    /// <summary>Sets the Thread dataset, as hex TLV, the server sends to Thread devices; HomeBlaze does not store it.</summary>
    /// <exception cref="InvalidOperationException"><see cref="ThreadBorderRouterUrl"/> is set, the controller is not connected, or its connection ended.</exception>
    public Task SetThreadDatasetAsync(string dataset, CancellationToken cancellationToken)
        => HasThreadBorderRouter
            ? throw new InvalidOperationException("The Thread dataset comes from the border router. Remove its URL to set one by hand.")
            : RequestAsync(connection => connection.SetThreadDatasetAsync(dataset, cancellationToken: cancellationToken));

    /// <inheritdoc />
    public Task ApplyConfigurationAsync(CancellationToken cancellationToken)
    {
        ReplaceSession();

        // After the session was replaced, so that a loop that wakes up uses the new one.
        ThreadBorderRouterMonitor.RequestCheck();
        try
        {
            _configurationChanged.Release();
        }
        catch (SemaphoreFullException)
        {
            // A change is already signaled and not yet consumed, which covers this one.
        }

        return Task.CompletedTask;
    }

    /// <summary>Sends a request on the current connection.</summary>
    /// <param name="request">The request.</param>
    /// <param name="consequence">What the end of the connection means for the request, appended to its message.</param>
    /// <exception cref="InvalidOperationException">The controller is not connected, or its connection was closed or lost while the request waited.</exception>
    internal Task<T> RequestAsync<T>(Func<IMatterController, Task<T>> request, string? consequence = null)
        => RequestAsync(_session, request, consequence);

    /// <summary>Sends a request on the connection of a session, so that the caller's other reads of the session belong to it.</summary>
    /// <param name="session">The session.</param>
    /// <param name="request">The request.</param>
    /// <param name="consequence">What the end of the connection means for the request, appended to its message.</param>
    /// <exception cref="InvalidOperationException">The session has no connection, or it was closed or lost while the request waited.</exception>
    private async Task<T> RequestAsync<T>(MatterSession session, Func<IMatterController, Task<T>> request, string? consequence = null)
    {
        var connection = GetConnection(session);
        try
        {
            return await request(connection);
        }
        catch (Exception exception) when (exception is ObjectDisposedException or WebSocketException)
        {
            throw CreateConnectionEndedException(exception, consequence);
        }
    }

    /// <inheritdoc cref="RequestAsync{T}(Func{IMatterController, Task{T}}, string?)"/>
    internal async Task RequestAsync(Func<IMatterController, Task> request)
    {
        var connection = GetConnection(_session);
        try
        {
            await request(connection);
        }
        catch (Exception exception) when (exception is ObjectDisposedException or WebSocketException)
        {
            throw CreateConnectionEndedException(exception);
        }
    }

    /// <summary>Gets the connection of a session.</summary>
    /// <exception cref="InvalidOperationException">The controller is not connected.</exception>
    private IMatterController GetConnection(MatterSession session)
        => session.Connection ?? throw new InvalidOperationException("The Matter controller is not connected. " + (StatusMessage ?? "It is connecting."));

    /// <summary>Gets the checks of the Thread border router.</summary>
    internal ThreadBorderRouterMonitor ThreadBorderRouterMonitor { get; }

    /// <summary>Gets the session of the configuration that was applied last.</summary>
    internal MatterSession Session => _session;

    internal void SetRunning()
    {
        Status = ServiceStatus.Running;
        ThreadBorderRouterMonitor.RequestCheck();
    }

    /// <summary>
    /// Shows whether commissioning has a Thread dataset: with a border router, HomeBlaze's entry on the server of the
    /// current connection, otherwise the server's default entry.
    /// </summary>
    internal void ShowThreadDatasetSet()
    {
        // The Thread checks and the connection loop both call this. Reading and writing under one lock makes the last
        // call show the latest value, instead of an earlier call overwriting it. The property's handlers run under the
        // lock, so they must not wait for the other writer.
        lock (_threadDatasetLock)
        {
            var session = _session;
            IsThreadDatasetSet = session.Connection is { } connection ? HasThreadDataset(session, connection) : null;
        }
    }

    /// <summary>Clears the state of the Thread border router.</summary>
    internal void ClearThreadBorderRouter() => ApplyThreadBorderRouter(null, null, null, null);

    internal void ApplyThreadBorderRouter(ThreadBorderRouterState? state, string? networkName, string? firmware, string? problem)
    {
        ShowThreadDatasetSet();
        ThreadNetworkName = networkName;
        ThreadFirmware = firmware;
        ThreadProblem = problem;

        // Last, so that whoever sees a new state sees the rest of the result too.
        ThreadState = state;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        ReplaceSession();

        // The checks report their own errors and end only with this token.
        using var checkCancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var threadBorderRouter = ThreadBorderRouterMonitor.RunAsync(checkCancellation.Token);
        try
        {
            await RunConnectionsAsync(stoppingToken);
        }
        finally
        {
            await checkCancellation.CancelAsync();
            await threadBorderRouter;
        }
    }

    private bool HasThreadDataset(MatterSession session, IMatterController connection)
        => session.ThreadBorderRouterUrl is null
            ? connection.ServerInfo.ThreadCredentialsSet
            : ThreadBorderRouterMonitor.GetDatasetId(connection) is not null;

    /// <summary>
    /// Gets the Thread entry to commission with: none without a border router, on the network only, or while the
    /// server's default entry is empty, because then no Thread network can be joined by mistake.
    /// </summary>
    /// <exception cref="InvalidOperationException">HomeBlaze's entry is not on this server, but its default entry holds a dataset.</exception>
    private string? GetThreadDatasetId(MatterSession session, IMatterController connection, bool networkOnly)
    {
        if (networkOnly || session.ThreadBorderRouterUrl is null)
        {
            return null;
        }

        if (GetThreadEntryProblem(session, connection) is not { } problem)
        {
            return ThreadBorderRouterMonitor.GetDatasetId(connection);
        }

        // Without an entry the server sends its default one, which can belong to another network.
        return connection.ServerInfo.ThreadCredentialsSet ? throw new InvalidOperationException(problem) : null;
    }

    /// <summary>Gets why HomeBlaze's Thread entry is not on the server of this connection, or null when it is.</summary>
    private string? GetThreadEntryProblem(MatterSession session, IMatterController connection)
    {
        if (session.Connection == connection && ThreadBorderRouterMonitor.GetDatasetId(connection) is not null)
        {
            return null;
        }

        const string Consequence = "so a device added over Bluetooth cannot join it";
        return ThreadProblem is { } problem
            ? $"The Thread network of the border router is not on the Matter server, {Consequence}: {problem}"
            : $"The Thread network of the border router has not been passed to the Matter server yet, {Consequence}. Wait until the Matter page shows the Thread network as passed to the Matter server.";
    }

    /// <summary>
    /// Starts a session with the current URLs and ends the previous one. The URLs are read and the session is replaced
    /// in one step, so the last of several calls decides. A property that is changed while they are read takes part in
    /// the new session or not, so every change must be followed by an apply.
    /// </summary>
    private void ReplaceSession()
    {
        MatterSession previous;
        lock (_sessionLock)
        {
            previous = _session;
            _session = new MatterSession(ServerUrl, ThreadBorderRouterUrl, new CancellationTokenSource());
        }

        previous.Replace();
    }

    /// <summary>Connects and reconnects until stopping. An unexpected error ends it, but is logged and shown.</summary>
    private async Task RunConnectionsAsync(CancellationToken stoppingToken)
    {
        try
        {
            await RunConnectionLoopAsync(stoppingToken);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            _logger.LogError(exception, "The Matter controller stopped connecting because of an unexpected error.");
            Status = ServiceStatus.Error;
            StatusMessage = $"The Matter controller stopped connecting because of an unexpected error ({exception.GetType().Name}). Restart HomeBlaze.";
        }
    }

    private async Task RunConnectionLoopAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var session = _session;
            if (!TryGetServerUrl(session.ServerUrl, out var serverUrl, out var serverUrlError))
            {
                // Logged once: the wait ends only with a configuration change or stopping.
                _logger.LogWarning("'{ServerUrl}' is not a valid server URL. {Reason}", session.ServerUrl, serverUrlError);
                Status = ServiceStatus.Error;
                StatusMessage = $"'{session.ServerUrl}' is not a valid server URL. {serverUrlError}";
                await WaitAsync(Timeout.InfiniteTimeSpan, stoppingToken);
                continue;
            }

            try
            {
                await RunConnectionAsync(session, serverUrl, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                ReportConnectionFailure(exception);
            }
            finally
            {
                _applier.Disconnect();
            }

            await WaitAsync(GetEffectiveRetryInterval(), stoppingToken);
        }

        Status = ServiceStatus.Stopped;
        StatusMessage = null;
    }

    private async Task RunConnectionAsync(MatterSession session, Uri serverUrl, CancellationToken stoppingToken)
    {
        // Canceled from the start when the session was already replaced, so no connection is made with it.
        using var connectionCancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, session.Replaced);
        try
        {
            Status = ServiceStatus.Starting;
            StatusMessage = null;
            await _applier.RunAsync(session, serverUrl, connectionCancellation.Token);
        }
        catch (OperationCanceledException) when (session.Replaced.IsCancellationRequested && !stoppingToken.IsCancellationRequested)
        {
            // The configuration was applied again: connect with the new session.
            StatusMessage = null;
        }
    }

    /// <summary>Waits for the delay, a configuration change or stopping, whichever comes first.</summary>
    private async Task WaitAsync(TimeSpan delay, CancellationToken stoppingToken)
    {
        try
        {
            await _configurationChanged.WaitAsync(delay, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // Stopping: the loop checks the token.
        }
    }

    /// <summary>Logs a failed or lost connection and reports it as the error status.</summary>
    private void ReportConnectionFailure(Exception exception)
    {
        // A closed, shut down or unreachable server is an outage, logged without a stack trace but with its cause.
        var cause = exception.GetBaseException();
        _logger.LogWarning(exception is WebSocketException ? null : exception, "The connection to the Matter server {Outcome}: {Message}{Cause}",
            IsConnected ? "was lost" : "failed", exception.Message, ReferenceEquals(cause, exception) ? "" : $" ({cause.Message})");
        Status = ServiceStatus.Error;
        StatusMessage = exception.Message;
    }

    /// <summary>
    /// Explains a request that the end of the connection failed: a configuration change or stopping disposes the
    /// connection, and a lost connection fails its requests with the error that closed it.
    /// </summary>
    private static InvalidOperationException CreateConnectionEndedException(Exception exception, string? consequence = null)
        => new((exception is ObjectDisposedException
            ? "The connection to the Matter server was closed."
            : "The connection to the Matter server was lost.") + consequence, exception);

    /// <summary>
    /// Logs the server's technical error, a user error without the stack trace, and returns the exception that explains
    /// it in plain words.
    /// </summary>
    private InvalidOperationException CreateCommissioningException(MatterException exception)
    {
        var message = MatterCommissioning.GetFailureMessage(exception, out var isUserError);
        if (isUserError)
        {
            _logger.LogInformation("Commissioning a Matter device failed: {Reason} The Matter server reported: {Details}", message, exception.Message);
        }
        else
        {
            _logger.LogWarning(exception, "Commissioning a Matter device failed.");
        }

        return new InvalidOperationException(message, exception);
    }

    private TimeSpan GetEffectiveRetryInterval()
    {
        if (RetryInterval <= TimeSpan.Zero)
        {
            return TimeSpan.FromSeconds(DefaultRetryIntervalSeconds);
        }

        return RetryInterval < MaxRetryInterval ? RetryInterval : MaxRetryInterval;
    }
}
