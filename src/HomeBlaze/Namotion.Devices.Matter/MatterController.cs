using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Net.WebSockets;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Devices;
using HomeBlaze.Abstractions.Networking;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Devices.Matter.Commissioning;
using Namotion.Devices.Matter.Runtime;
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
    private readonly MatterCommissioning _commissioning;
    private readonly Lock _sessionLock = new();

    // Released by ApplyConfigurationAsync, so a retry wait or a configuration error ends early.
    private readonly MatterConfigurationSignal _configurationChanged = new();

    // Replaced under _sessionLock, at the start and by an apply that changes a URL. Both loops read it, never the URL properties.
    private volatile MatterSession _session = new(DefaultServerUrl, null, new CancellationTokenSource());

    public MatterController(ILogger<MatterController> logger)
    {
        _logger = logger;
        _applier = new MatterEventApplier(this, logger);
        _commissioning = new MatterCommissioning(logger);
        ThreadBorderRouter = new ThreadBorderRouterCoordinator(this, logger);
        ServerUrl = DefaultServerUrl;
        RetryInterval = TimeSpan.FromSeconds(DefaultRetryIntervalSeconds);
        Nodes = [];
    }

    /// <summary>Gets or sets the server URL: <c>unix:///path/to/socket</c>, except on Windows, or <c>ws://host:5580/ws</c> (<c>wss://</c> for TLS).</summary>
    [Configuration]
    public partial string ServerUrl { get; set; }

    /// <summary>Gets or sets how long to wait before connecting again after the connection failed or was lost.</summary>
    [Configuration]
    public partial TimeSpan RetryInterval { get; set; }

    /// <summary>
    /// Gets or sets the REST API of the OpenThread Border Router, <c>unix:///path/to/socket</c> (except on Windows) or
    /// <c>http://host:8081</c>, or null for none. The controller then creates the border router's network when there is
    /// none and passes its dataset to the server, so the dataset cannot be set by hand.
    /// </summary>
    [Configuration]
    public partial string? ThreadBorderRouterUrl { get; set; }

    /// <summary>Gets the commissioned nodes by node ID.</summary>
    [State]
    public partial Dictionary<ulong, MatterNode> Nodes { get; internal set; }

    /// <inheritdoc />
    [State]
    public partial bool IsConnected { get; internal set; }

    // Always set after StatusMessage, so that a reader that sees a status also sees its message.
    /// <inheritdoc />
    [State]
    public partial ServiceStatus Status { get; internal set; }

    /// <inheritdoc />
    [State]
    public partial string? StatusMessage { get; internal set; }

    /// <summary>Gets the server and Matter SDK version, or null before the first connection and after a lost one.</summary>
    [State(Position = 400)]
    public partial string? ServerVersion { get; internal set; }

    /// <summary>Gets whether the server can commission over Bluetooth, or null before the first connection and after a lost one.</summary>
    [State(Position = 401)]
    public partial bool? IsBluetoothEnabled { get; internal set; }

    /// <summary>Gets whether Wi-Fi credentials for commissioning are set, or null before the first connection and after a lost one.</summary>
    [State(Position = 402)]
    public partial bool? AreWifiCredentialsSet { get; internal set; }

    /// <summary>Gets whether a Thread dataset for commissioning is set, or null before the first connection and after a lost one.</summary>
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
    /// Gets why a <see cref="ServerUrl"/> cannot be used, or null when it can: a <c>ws://</c> or <c>wss://</c> URL, or,
    /// except on Windows, where matterjs-server does not run, a socket by its absolute path, <c>unix:///path/to/socket</c>.
    /// </summary>
    public static string? GetServerUrlError(string? serverUrl)
    {
        MatterServerUrl.TryParse(serverUrl, out _, out var error);
        return error;
    }

    /// <summary>
    /// Gets why a <see cref="ThreadBorderRouterUrl"/> cannot be used, or null when it can or is empty: an <c>http://</c>
    /// or <c>https://</c> address without a path, user, query or fragment, or, except on Windows, where the border router
    /// does not run, a socket by its absolute path, <c>unix:///path/to/socket</c>.
    /// </summary>
    public static string? GetThreadBorderRouterUrlError(string? url) => MatterServerUrl.GetThreadBorderRouterError(url);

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
    /// Commissions a device; the node then appears in <see cref="Nodes"/>. Canceling only stops waiting: the server keeps
    /// commissioning, and while it does, a commissioning that fails says that the previous commissioning is still running.
    /// With a border router, a device that is not found on the network gets the dataset of HomeBlaze's Thread entry.
    /// </summary>
    /// <returns>The node ID of the commissioned device.</returns>
    /// <exception cref="OperationCanceledException">The wait was canceled, also before the request was sent.</exception>
    /// <exception cref="ArgumentException">The code is empty.</exception>
    /// <exception cref="InvalidOperationException">
    /// The controller is not connected, its connection ended, the border router's dataset was not passed to the server
    /// yet, or commissioning failed; the message says why in plain words.
    /// </exception>
    public async Task<ulong> CommissionAsync(string code, bool networkOnly, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await _commissioning.RunAsync(SendCommissioningAsync(code, networkOnly), cancellationToken);
    }

    // Without the caller's cancellation, so that a canceled request is tracked until the server ends the commissioning.
    private async Task<ulong> SendCommissioningAsync(string code, bool networkOnly)
    {
        var session = _session;
        return (await RequestAsync(session, connection => ThreadBorderRouter.CommissionAsync(session, connection, code, networkOnly, CancellationToken.None),
            " The device can still appear in the list.")).NodeId;
    }

    /// <summary>Decodes a QR code payload or manual pairing code without contacting the device and plans its commissioning.</summary>
    /// <exception cref="InvalidOperationException">The controller is not connected, its connection ended, or the code is not valid.</exception>
    public async Task<MatterCommissioningPlan> PlanCommissioningAsync(string code, CancellationToken cancellationToken)
    {
        try
        {
            var session = _session;
            return await RequestAsync(session, async connection =>
                ThreadBorderRouter.Plan(session, connection, await connection.ParseOnboardingPayloadAsync(code, cancellationToken)));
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

    /// <summary>
    /// Applies the configuration: a changed <see cref="ServerUrl"/> or <see cref="ThreadBorderRouterUrl"/> drops the
    /// current connection and connects with the new URLs; any other change, or none, keeps a running connection. Either
    /// way a retry wait ends, so a save after a lost connection connects again at once; a save while connected makes the
    /// next retry after a loss start at once.
    /// </summary>
    public Task ApplyConfigurationAsync(CancellationToken cancellationToken)
    {
        ReplaceSessionIfChanged();

        // After the session was replaced, so that a loop that wakes up uses the new one.
        ThreadBorderRouter.RequestCheck();
        _configurationChanged.Release();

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

    /// <summary>Gets the coordination of the Thread border router with commissioning.</summary>
    internal ThreadBorderRouterCoordinator ThreadBorderRouter { get; }

    /// <summary>Gets the session of the configuration that was applied last.</summary>
    internal MatterSession Session => _session;

    /// <summary>Gets the applier of the server's events.</summary>
    internal MatterEventApplier Applier => _applier;

    /// <summary>Publishes the connection of a session once its snapshot is about to be applied.</summary>
    internal void SetConnected(MatterSession session, IMatterController connection)
    {
        session.Connection = connection;
        IsConnected = true;
        ApplyServerInfo(connection.ServerInfo);
    }

    internal void SetRunning()
    {
        Status = ServiceStatus.Running;
        ThreadBorderRouter.RequestCheck();
    }

    internal void ApplyServerInfo(MatterServerInfo? serverInfo)
    {
        ServerVersion = serverInfo?.SdkVersion;
        IsBluetoothEnabled = serverInfo?.BluetoothEnabled;
        AreWifiCredentialsSet = serverInfo?.WifiCredentialsSet;
        ThreadBorderRouter.ShowThreadDatasetSet();
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        ReplaceSession();

        // The checks report their own errors and end only with this token.
        using var checkCancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var threadBorderRouter = ThreadBorderRouter.RunAsync(checkCancellation.Token);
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

    /// <summary>Starts a session with the current URLs when one of them differs from the current session's.</summary>
    private void ReplaceSessionIfChanged()
    {
        MatterSession previous;
        lock (_sessionLock)
        {
            previous = _session;
            if (previous.ServerUrl == ServerUrl && previous.ThreadBorderRouterUrl == MatterSession.Normalize(ThreadBorderRouterUrl))
            {
                return;
            }

            _session = new MatterSession(ServerUrl, ThreadBorderRouterUrl, new CancellationTokenSource());
        }

        previous.Replace();
    }

    /// <summary>
    /// Starts a session with the current URLs and ends the previous one. The URLs are read and the session is replaced
    /// in one step, so the last of several calls decides.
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
            StatusMessage = $"The Matter controller stopped connecting because of an unexpected error ({exception.GetType().Name}). Restart HomeBlaze.";
            Status = ServiceStatus.Error;
        }
    }

    private async Task RunConnectionLoopAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var session = ReadSession();
            if (!MatterServerUrl.TryParse(session.ServerUrl, out var serverUrl, out var serverUrlError))
            {
                // Logged once: the wait ends only with a configuration change or stopping.
                _logger.LogWarning("'{ServerUrl}' is not a valid server URL. {Reason}", session.ServerUrl, serverUrlError);
                StatusMessage = $"'{session.ServerUrl}' is not a valid server URL. {serverUrlError}";
                Status = ServiceStatus.Error;
                await _configurationChanged.WaitAsync(delay: null, stoppingToken);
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
                _applier.EndConnection(isStopping: stoppingToken.IsCancellationRequested);
            }

            await _configurationChanged.WaitAsync(GetEffectiveRetryInterval(), stoppingToken);
        }

        StatusMessage = null;
        Status = ServiceStatus.Stopped;
    }

    /// <summary>Gets the session to connect with; a configuration change signaled before is covered by it.</summary>
    private MatterSession ReadSession()
    {
        _configurationChanged.Consume();
        return _session;
    }

    private async Task RunConnectionAsync(MatterSession session, Uri serverUrl, CancellationToken stoppingToken)
    {
        // Canceled from the start when the session was already replaced, so no connection is made with it.
        using var connectionCancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, session.Replaced);
        try
        {
            StatusMessage = null;
            Status = ServiceStatus.Starting;
            await _applier.RunAsync(session, serverUrl, connectionCancellation.Token);
        }
        catch (OperationCanceledException) when (session.Replaced.IsCancellationRequested && !stoppingToken.IsCancellationRequested)
        {
            // A URL changed: connect again with the new session.
            StatusMessage = null;
        }
    }

    /// <summary>Logs a failed or lost connection and reports it as the error status.</summary>
    private void ReportConnectionFailure(Exception exception)
    {
        // A closed, shut down or unreachable server is an outage, logged without a stack trace but with its cause.
        var cause = exception.GetBaseException();
        _logger.LogWarning(exception is WebSocketException ? null : exception, "The connection to the Matter server {Outcome}: {Message}{Cause}",
            IsConnected ? "was lost" : "failed", exception.Message, ReferenceEquals(cause, exception) ? "" : $" ({cause.Message})");
        StatusMessage = exception.Message;
        Status = ServiceStatus.Error;
    }

    /// <summary>
    /// Explains a request that the end of the connection failed: a configuration change or stopping disposes the
    /// connection, and a lost connection fails its requests with the error that closed it.
    /// </summary>
    private static InvalidOperationException CreateConnectionEndedException(Exception exception, string? consequence = null)
        => new((exception is ObjectDisposedException
            ? "The connection to the Matter server was closed."
            : "The connection to the Matter server was lost.") + consequence, exception);

    /// <summary>Logs the server's technical error and returns the exception that explains it in plain words.</summary>
    private InvalidOperationException CreateCommissioningException(MatterException exception)
        => new(_commissioning.LogFailure(exception), exception);

    private TimeSpan GetEffectiveRetryInterval()
    {
        if (RetryInterval <= TimeSpan.Zero)
        {
            return TimeSpan.FromSeconds(DefaultRetryIntervalSeconds);
        }

        return RetryInterval < MaxRetryInterval ? RetryInterval : MaxRetryInterval;
    }
}
