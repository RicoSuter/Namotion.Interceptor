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
    private readonly Lock _connectionLock = new();

    // Released by ApplyConfigurationAsync, so a retry wait or a configuration error ends early.
    private readonly SemaphoreSlim _configurationChanged = new(0, 1);

    // Set under _connectionLock; canceled by a configuration change to drop the current connection.
    private CancellationTokenSource? _connectionCancellation;
    private volatile IMatterController? _connection;

    public MatterController(ILogger<MatterController> logger)
    {
        _logger = logger;
        _applier = new MatterEventApplier(this, logger);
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

    /// <summary>Commissions a device; the node then appears in <see cref="Nodes"/>. Canceling only stops waiting.</summary>
    /// <returns>The node ID of the commissioned device.</returns>
    /// <exception cref="InvalidOperationException">The controller is not connected, its connection ended, or commissioning failed; the message says why in plain words.</exception>
    public async Task<ulong> CommissionAsync(string code, bool networkOnly, CancellationToken cancellationToken)
    {
        try
        {
            return (await RequestAsync(connection => connection.CommissionAsync(code, networkOnly, cancellationToken), " The device can still appear in the list.")).NodeId;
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

    /// <inheritdoc />
    public Task ApplyConfigurationAsync(CancellationToken cancellationToken)
    {
        lock (_connectionLock)
        {
            _connectionCancellation?.Cancel();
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
    internal async Task<T> RequestAsync<T>(Func<IMatterController, Task<T>> request, string? consequence = null)
    {
        var connection = GetConnection();
        try
        {
            return await request(connection);
        }
        catch (Exception exception) when (exception is ObjectDisposedException or WebSocketException)
        {
            throw CreateConnectionEndedException(exception, consequence);
        }
    }

    /// <inheritdoc cref="RequestAsync{T}"/>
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
            Status = ServiceStatus.Error;
            StatusMessage = $"The Matter controller stopped connecting because of an unexpected error ({exception.GetType().Name}). Restart HomeBlaze.";
        }
    }

    private async Task RunConnectionLoopAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            if (!TryGetServerUrl(ServerUrl, out var serverUrl, out var serverUrlError))
            {
                // Logged once: the wait ends only with a configuration change or stopping.
                _logger.LogWarning("'{ServerUrl}' is not a valid server URL. {Reason}", ServerUrl, serverUrlError);
                Status = ServiceStatus.Error;
                StatusMessage = $"'{ServerUrl}' is not a valid server URL. {serverUrlError}";
                await WaitAsync(Timeout.InfiniteTimeSpan, stoppingToken);
                continue;
            }

            try
            {
                await RunConnectionAsync(serverUrl, stoppingToken);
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
                Disconnect();
            }

            await WaitAsync(GetEffectiveRetryInterval(), stoppingToken);
        }

        Status = ServiceStatus.Stopped;
        StatusMessage = null;
    }

    private async Task RunConnectionAsync(Uri serverUrl, CancellationToken stoppingToken)
    {
        using var connectionCancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        lock (_connectionLock)
        {
            _connectionCancellation = connectionCancellation;
        }

        try
        {
            Status = ServiceStatus.Starting;
            StatusMessage = null;
            await _applier.RunAsync(serverUrl, connectionCancellation.Token);
        }
        catch (OperationCanceledException) when (connectionCancellation.IsCancellationRequested && !stoppingToken.IsCancellationRequested)
        {
            // The configuration changed: connect again with the new URL.
            StatusMessage = null;
        }
        finally
        {
            lock (_connectionLock)
            {
                _connectionCancellation = null;
            }
        }
    }

    private void Disconnect()
    {
        ApplyServerInfo(null);
        foreach (var node in Nodes.Values)
        {
            MatterNodeReconciler.Disconnect(node);
        }

        // Last, so that a reader that sees the controller disconnected also sees the readings cleared.
        IsConnected = false;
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
