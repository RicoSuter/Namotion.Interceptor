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
    private readonly Lock _connectionLock = new();

    // Released by ApplyConfigurationAsync, so a retry wait or a configuration error ends early. Not disposed: a
    // SemaphoreSlim only needs disposal once its wait handle was used, and this one is only awaited, so a save that still
    // runs after Dispose can release it.
    private readonly SemaphoreSlim _configurationChanged = new(0, 1);

    // Set under _connectionLock while a connection runs, with the URL it uses; canceled by a configuration change of the URL.
    private CancellationTokenSource? _connectionCancellation;
    private string? _connectionServerUrl;
    private volatile IMatterController? _connection;

    public MatterController(ILogger<MatterController> logger)
    {
        _logger = logger;
        _applier = new MatterEventApplier(this, logger);
        _commissioning = new MatterCommissioning(logger);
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
    /// </summary>
    /// <returns>The node ID of the commissioned device.</returns>
    /// <exception cref="OperationCanceledException">The wait was canceled, also before the request was sent.</exception>
    /// <exception cref="ArgumentException">The code is empty.</exception>
    /// <exception cref="InvalidOperationException">The controller is not connected, its connection ended, or commissioning failed; the message says why in plain words.</exception>
    public async Task<ulong> CommissionAsync(string code, bool networkOnly, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var connection = GetConnection();
        var searchedBluetooth = !networkOnly && connection.ServerInfo.BluetoothEnabled;
        return await _commissioning.RunAsync(connection, SendCommissioningAsync(connection, code, networkOnly), searchedBluetooth, cancellationToken);
    }

    // Without the caller's cancellation, so that a canceled request is tracked until the server ends the commissioning.
    private static async Task<ulong> SendCommissioningAsync(IMatterController connection, string code, bool networkOnly)
        => (await RequestAsync(connection, connection => connection.CommissionAsync(code, networkOnly, CancellationToken.None), " The device can still appear in the list.")).NodeId;

    /// <summary>Decodes a QR code payload or manual pairing code without contacting the device and plans its commissioning.</summary>
    /// <exception cref="InvalidOperationException">The controller is not connected, its connection ended, or the code is not valid.</exception>
    public async Task<MatterCommissioningPlan> PlanCommissioningAsync(string code, CancellationToken cancellationToken)
    {
        try
        {
            return await RequestAsync(async connection => MatterCommissioning.Plan(
                await connection.ParseOnboardingPayloadAsync(code, cancellationToken), connection.ServerInfo));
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
    /// <exception cref="InvalidOperationException">The controller is not connected, or its connection ended.</exception>
    public Task SetThreadDatasetAsync(string dataset, CancellationToken cancellationToken)
        => RequestAsync(connection => connection.SetThreadDatasetAsync(dataset, cancellationToken));

    /// <summary>
    /// Applies the configuration: a changed <see cref="ServerUrl"/> drops the current connection and connects to the new
    /// URL; any other change, or none, keeps a running connection. Either way a retry wait ends, so a save after a lost
    /// connection connects again at once; a save while connected makes the next retry after a loss start at once.
    /// </summary>
    public Task ApplyConfigurationAsync(CancellationToken cancellationToken)
    {
        lock (_connectionLock)
        {
            // The retry interval is read when the next wait begins, so only a new URL needs a new connection. The callbacks
            // run on the thread pool, so the connection does not end on this thread and under this lock.
            if (_connectionCancellation is not null && ServerUrl != _connectionServerUrl)
            {
                _ = _connectionCancellation.CancelAsync();
            }
        }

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
        => RequestAsync(GetConnection(), request, consequence);

    /// <summary>Sends a request on a connection.</summary>
    /// <inheritdoc cref="RequestAsync{T}(Func{IMatterController, Task{T}}, string?)"/>
    private static async Task<T> RequestAsync<T>(IMatterController connection, Func<IMatterController, Task<T>> request, string? consequence)
    {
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
        var connection = GetConnection();
        try
        {
            await request(connection);
        }
        catch (Exception exception) when (exception is ObjectDisposedException or WebSocketException)
        {
            throw CreateConnectionEndedException(exception);
        }
    }

    /// <summary>Gets the current connection.</summary>
    /// <exception cref="InvalidOperationException">The controller is not connected.</exception>
    private IMatterController GetConnection()
        => _connection ?? throw new InvalidOperationException("The Matter controller is not connected. " + (StatusMessage ?? "It is connecting."));

    /// <summary>Gets the applier of the server's events.</summary>
    internal MatterEventApplier Applier => _applier;

    /// <summary>Publishes the connection once its snapshot is about to be applied.</summary>
    internal void SetConnected(IMatterController connection)
    {
        _connection = connection;
        IsConnected = true;
        ApplyServerInfo(connection.ServerInfo);
    }

    internal void SetRunning() => Status = ServiceStatus.Running;

    /// <summary>Withdraws the connection before it is disposed, so that no request starts on a disposed connection.</summary>
    internal void ClearConnection() => _connection = null;

    internal void ApplyServerInfo(MatterServerInfo? serverInfo)
    {
        ServerVersion = serverInfo?.SdkVersion;
        IsBluetoothEnabled = serverInfo?.BluetoothEnabled;
        AreWifiCredentialsSet = serverInfo?.WifiCredentialsSet;
        IsThreadDatasetSet = serverInfo?.ThreadCredentialsSet;
    }

    /// <inheritdoc />
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => RunConnectionsAsync(stoppingToken);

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
            using var connectionCancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            if (!TryStartConnection(connectionCancellation, out var serverUrl, out var serverUrlText, out var serverUrlError))
            {
                // Logged once: the wait ends only with a configuration change or stopping.
                _logger.LogWarning("'{ServerUrl}' is not a valid server URL. {Reason}", serverUrlText, serverUrlError);
                StatusMessage = $"'{serverUrlText}' is not a valid server URL. {serverUrlError}";
                Status = ServiceStatus.Error;
                await WaitAsync(delay: null, stoppingToken);
                continue;
            }

            try
            {
                await RunConnectionAsync(serverUrl, connectionCancellation, stoppingToken);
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
                EndConnection(stoppingToken);
            }

            await WaitAsync(GetEffectiveRetryInterval(), stoppingToken);
        }

        StatusMessage = null;
        Status = ServiceStatus.Stopped;
    }

    /// <summary>
    /// Reads <see cref="ServerUrl"/> and, when it is valid, registers the connection, both under the lock that
    /// <see cref="ApplyConfigurationAsync"/> takes: a change before is read here, a change after sees the connection.
    /// </summary>
    private bool TryStartConnection(
        CancellationTokenSource connectionCancellation, [NotNullWhen(true)] out Uri? serverUrl, out string serverUrlText, [NotNullWhen(false)] out string? serverUrlError)
    {
        lock (_connectionLock)
        {
            // A signal from before is covered by the URL read now.
            _configurationChanged.Wait(0, CancellationToken.None);
            serverUrlText = ServerUrl;
            if (!MatterServerUrl.TryParse(serverUrlText, out serverUrl, out serverUrlError))
            {
                return false;
            }

            _connectionCancellation = connectionCancellation;
            _connectionServerUrl = serverUrlText;
            return true;
        }
    }

    private async Task RunConnectionAsync(Uri serverUrl, CancellationTokenSource connectionCancellation, CancellationToken stoppingToken)
    {
        try
        {
            StatusMessage = null;
            Status = ServiceStatus.Starting;
            await _applier.RunAsync(serverUrl, connectionCancellation.Token);
        }
        catch (OperationCanceledException) when (connectionCancellation.IsCancellationRequested && !stoppingToken.IsCancellationRequested)
        {
            // The URL changed: connect again with the new one.
            StatusMessage = null;
        }
    }

    /// <summary>
    /// Unregisters the connection and reports it ended: after a lost connection, readings are cleared; on stopping,
    /// values keep their last state and only report disconnected, as the other integrations do.
    /// </summary>
    private void EndConnection(CancellationToken stoppingToken)
    {
        lock (_connectionLock)
        {
            _connectionCancellation = null;
            _connectionServerUrl = null;
        }

        if (stoppingToken.IsCancellationRequested)
        {
            foreach (var node in Nodes.Values)
            {
                MatterNodeReconciler.MarkDisconnected(node);
            }
        }
        else
        {
            ApplyServerInfo(null);
            foreach (var node in Nodes.Values)
            {
                MatterNodeReconciler.Disconnect(node);
            }
        }

        // Last, so that a reader that sees the controller disconnected also sees the nodes disconnected.
        IsConnected = false;
    }

    /// <summary>Waits for the delay, a configuration change or stopping, whichever comes first.</summary>
    /// <param name="delay">The longest wait, or null to wait only for a configuration change or stopping.</param>
    /// <param name="stoppingToken">The token that stops the controller.</param>
    private async Task WaitAsync(TimeSpan? delay, CancellationToken stoppingToken)
    {
        try
        {
            if (delay is { } timeout)
            {
                await _configurationChanged.WaitAsync(timeout, stoppingToken);
            }
            else
            {
                await _configurationChanged.WaitAsync(stoppingToken);
            }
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
        => new(_commissioning.LogFailure(exception, searchedBluetooth: false), exception);

    private TimeSpan GetEffectiveRetryInterval()
    {
        if (RetryInterval <= TimeSpan.Zero)
        {
            return TimeSpan.FromSeconds(DefaultRetryIntervalSeconds);
        }

        return RetryInterval < MaxRetryInterval ? RetryInterval : MaxRetryInterval;
    }
}
