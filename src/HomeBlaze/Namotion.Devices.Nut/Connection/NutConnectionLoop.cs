using System.Net;
using System.Net.Sockets;
using HomeBlaze.Abstractions;
using Microsoft.Extensions.Logging;
using Namotion.Devices.Nut.Protocol;

namespace Namotion.Devices.Nut.Connection;

/// <summary>
/// The background loop of a <see cref="NutServer"/>: connects with its configuration, polls the UPS of the server and
/// applies every poll to it until the configuration changes, the service stops or the connection fails, then connects
/// again.
/// </summary>
internal sealed class NutConnectionLoop
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);

    private readonly NutServer _server;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _configurationChanged = new(0, 1);

    // Read and written by the polling loop only.
    private (string HostAddress, int Port)? _stateEndpoint;

    public NutConnectionLoop(NutServer server, ILogger logger)
    {
        _server = server;
        _logger = logger;
    }

    /// <summary>
    /// Ends the current wait of the loop, or the next one, so the loop reads the configuration again.
    /// </summary>
    public void NotifyConfigurationChanged()
    {
        try
        {
            _configurationChanged.Release();
        }
        catch (SemaphoreFullException)
        {
            // A change is already pending.
        }
    }

    public async Task RunAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var hostAddress = UpdateEndpoint(out var port);
            if (hostAddress is null)
            {
                _server.IsConnected = false;
                _server.Status = ServiceStatus.Stopped;
                _server.StatusMessage = NutStatusMessages.NoHostAddress;
                await WaitForConfigurationChangeAsync(Timeout.InfiniteTimeSpan, stoppingToken);
                continue;
            }

            if (port is <= IPEndPoint.MinPort or > IPEndPoint.MaxPort)
            {
                SetError(NutStatusMessages.InvalidPort);
                await WaitForConfigurationChangeAsync(Timeout.InfiniteTimeSpan, stoppingToken);
                continue;
            }

            // A control character would end the command line early, so such credentials are never sent.
            var credentials = GetCredentials();
            if (credentials is { } login &&
                (NutLineParser.ContainsControlCharacter(login.Username) || NutLineParser.ContainsControlCharacter(login.Password)))
            {
                SetError(NutStatusMessages.InvalidCredentials);
                await WaitForConfigurationChangeAsync(Timeout.InfiniteTimeSpan, stoppingToken);
                continue;
            }

            if (await ConnectAndPollAsync(hostAddress, port, credentials, stoppingToken) is { } retryDelay)
            {
                await WaitForConfigurationChangeAsync(retryDelay, stoppingToken);
            }
        }

        MarkDevicesStale();
        _server.IsConnected = false;
        _server.Status = ServiceStatus.Stopped;
        _server.StatusMessage = null;
    }

    /// <returns>The configured host address, or null when none is configured. Clears the state of the previous
    /// server when the host address or the port changed.</returns>
    private string? UpdateEndpoint(out int port)
    {
        // Read once: the configuration may be written while the loop runs.
        var configuredHostAddress = _server.HostAddress;
        var hostAddress = string.IsNullOrWhiteSpace(configuredHostAddress) ? null : configuredHostAddress.Trim();
        port = _server.Port;
        var endpoint = (hostAddress ?? string.Empty, port);
        if (_stateEndpoint is { } stateEndpoint && stateEndpoint != endpoint)
        {
            _server.ClearServerState();
        }

        _stateEndpoint = endpoint;
        return hostAddress;
    }

    /// <returns>The credentials to log in with, or null when the username or the password is blank.</returns>
    private (string Username, string Password)? GetCredentials()
    {
        var username = _server.Username;
        var password = _server.Password;
        return string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password) ? null : (username, password);
    }

    /// <summary>
    /// Connects and polls until the configuration changes, the service stops or the connection fails. The
    /// connection is closed before this returns.
    /// </summary>
    /// <returns>How long to wait for a configuration change before the next attempt, or null to reconnect at once.</returns>
    private async Task<TimeSpan?> ConnectAndPollAsync(
        string hostAddress, int port, (string Username, string Password)? credentials, CancellationToken stoppingToken)
    {
        NutClient? client = null;
        try
        {
            _server.Status = ServiceStatus.Starting;
            _server.StatusMessage = NutStatusMessages.Connecting;
            client = new NutClient(await ConnectAsync(hostAddress, port, stoppingToken), _server.TimeProvider, RequestTimeout);
            if (credentials is { } login)
            {
                await client.LoginAsync(login.Username, login.Password, stoppingToken);
            }

            _server.Status = ServiceStatus.Running;
            _server.StatusMessage = null;
            _server.IsConnected = true;
            await RunPollingLoopAsync(client, stoppingToken);

            // Only a client that is in sync may send another request.
            await client.LogoutAsync(CancellationToken.None);
            return null;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "NUT server {HostAddress}:{Port} connection failed.", hostAddress, port);
            MarkDevicesStale();
            SetError(NutStatusMessages.Describe(exception));
            return _server.EffectiveRetryInterval;
        }
        finally
        {
            _server.IsConnected = false;
            if (client is not null)
            {
                await client.DisposeAsync();
            }
        }
    }

    /// <exception cref="TimeoutException">The connection was not established within <see cref="ConnectTimeout"/>.</exception>
    private async Task<Stream> ConnectAsync(string hostAddress, int port, CancellationToken stoppingToken)
    {
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            using var timeout = new CancellationTokenSource(ConnectTimeout, _server.TimeProvider);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, timeout.Token);
            try
            {
                await socket.ConnectAsync(hostAddress, port, linked.Token);
            }
            catch (OperationCanceledException exception) when (!stoppingToken.IsCancellationRequested)
            {
                throw new TimeoutException($"Connecting to {hostAddress}:{port} did not complete within {ConnectTimeout.TotalSeconds} s.", exception);
            }

            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Polls until the configuration changes or the service stops while the loop waits between polls, so the client
    /// is in sync when this returns.
    /// </summary>
    private async Task RunPollingLoopAsync(NutClient client, CancellationToken stoppingToken)
    {
        while (true)
        {
            await PollAsync(client, stoppingToken);
            if (await WaitForConfigurationChangeAsync(_server.EffectivePollingInterval, stoppingToken) ||
                stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    private async Task PollAsync(NutClient client, CancellationToken stoppingToken)
    {
        var entries = await client.ListUpsAsync(stoppingToken);
        var now = _server.TimeProvider.GetUtcNow();
        var devices = _server.Devices;
        var polledDevices = new Dictionary<string, NutUps>(entries.Count, StringComparer.Ordinal);
        var hasNewUps = false;
        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            if (!devices.TryGetValue(entry.Name, out var ups))
            {
                ups = new NutUps(entry.Name);
                hasNewUps = true;
            }

            if (!polledDevices.TryAdd(entry.Name, ups))
            {
                throw new NutProtocolException($"The NUT server listed the UPS '{entry.Name}' twice.");
            }

            try
            {
                var variables = await client.ListVariablesAsync(entry.Name, stoppingToken);
                ups.Update(entry.Description, variables, now, _logger);
            }
            catch (NutException exception) when (exception.Code is "DATA-STALE" or "DRIVER-NOT-CONNECTED" or "UNKNOWN-UPS")
            {
                _logger.LogDebug(exception, "NUT UPS {Name} is unavailable.", entry.Name);
                ups.MarkStale();
            }
        }

        // Every polled name is in the dictionary already unless one is new, so equal counts mean an equal set of names.
        if (hasNewUps || polledDevices.Count != devices.Count)
        {
            _server.Devices = polledDevices;
        }

        _server.LastUpdated = now;
    }

    private void MarkDevicesStale()
    {
        foreach (var ups in _server.Devices.Values)
        {
            ups.MarkStale();
        }
    }

    /// <returns>True when the configuration changed within <paramref name="timeout"/>, measured on <see cref="NutServer.TimeProvider"/>.</returns>
    private async Task<bool> WaitForConfigurationChangeAsync(TimeSpan timeout, CancellationToken stoppingToken)
    {
        if (timeout == Timeout.InfiniteTimeSpan)
        {
            try
            {
                await _configurationChanged.WaitAsync(stoppingToken);
                return true;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return false;
            }
        }

        // A canceled wait never takes the semaphore, so a change released after the timeout stays pending for the next wait.
        using var timeoutSource = new CancellationTokenSource(timeout, _server.TimeProvider);
        using var linkedSource = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, timeoutSource.Token);
        try
        {
            await _configurationChanged.WaitAsync(linkedSource.Token);
            return true;
        }
        catch (OperationCanceledException) when (linkedSource.IsCancellationRequested)
        {
            return false;
        }
    }

    private void SetError(string message)
    {
        _server.IsConnected = false;
        _server.Status = ServiceStatus.Error;
        _server.StatusMessage = message;
    }
}
