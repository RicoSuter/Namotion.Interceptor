using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Namotion.Matter.Events;
using Namotion.Matter.Server.Protocol;
using Namotion.Matter.Values;

namespace Namotion.Matter.Server;

/// <summary>
/// A connection to a matterjs-server (the Open Home Foundation Matter Server) over its WebSocket API. A closed
/// connection is not reopened; create a new controller instead.
/// </summary>
public sealed class MatterServerController : IMatterController
{
    private const ulong FirstGroupNodeId = 0xFFFF_FFFF_FFFF_0000;
    private static readonly TimeSpan MinTimedRequestTimeout = TimeSpan.FromMilliseconds(1);
    private static readonly TimeSpan MaxTimedRequestTimeout = TimeSpan.FromMilliseconds(ushort.MaxValue);

    private readonly MatterServerConnection _connection;
    private readonly Channel<MatterControllerEvent> _events = Channel.CreateUnbounded<MatterControllerEvent>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
    private volatile MatterServerInfo _serverInfo;

    private MatterServerController(MatterServerConnection connection)
    {
        _connection = connection;
        _serverInfo = connection.ServerInfo;
    }

    /// <inheritdoc />
    public MatterServerInfo ServerInfo => _serverInfo;

    /// <inheritdoc />
    public ChannelReader<MatterControllerEvent> Events => _events.Reader;

    /// <summary>Connects to a server and checks that its schema version is supported.</summary>
    /// <param name="serverUrl">
    /// The server URL: <c>ws://host:5580/ws</c>, <c>wss://...</c> or, on Linux and macOS, <c>unix:///path/to/socket</c>
    /// with the socket's absolute path.
    /// </param>
    /// <param name="options">The options, or null for the defaults.</param>
    /// <param name="logger">The logger, or null for none.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="ArgumentException">
    /// The URL is relative, its scheme is not supported, a <c>unix</c> URL does not name an absolute socket path or has a host, query or
    /// fragment, or a <c>unix</c> URL is used on Windows.
    /// </exception>
    /// <exception cref="ArgumentNullException"><see cref="MatterServerOptions.TimeProvider"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An option is out of its range, see <see cref="MatterServerOptions"/>.</exception>
    /// <exception cref="WebSocketException">The server refused the connection, or closed it before sending its information.</exception>
    /// <exception cref="MatterException">The server's information could not be read, is not a text message or exceeds <see cref="MatterServerOptions.MaxMessageSize"/>.</exception>
    /// <exception cref="NotSupportedException">The server's schema version is not supported.</exception>
    /// <exception cref="TimeoutException">The server did not accept the connection and send its information within <see cref="MatterServerOptions.ConnectTimeout"/>.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public static async Task<MatterServerController> ConnectAsync(
        Uri serverUrl,
        MatterServerOptions? options = null,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(serverUrl);
        if (!serverUrl.IsAbsoluteUri)
        {
            throw new ArgumentException($"The Matter server URL '{serverUrl}' must be absolute, such as ws://host:5580/ws.", nameof(serverUrl));
        }

        options ??= new MatterServerOptions();
        options.ThrowIfInvalid();
        var connection = await MatterServerConnection.ConnectAsync(serverUrl, options, logger, cancellationToken).ConfigureAwait(false);
        try
        {
            MatterServerMessages.ThrowIfUnsupported(connection.ServerInfo);
            var controller = new MatterServerController(connection);
            connection.StartReceiving(controller.HandleEvent, controller.HandleConnectionLost);
            return controller;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MatterNode>> StartListeningAsync(CancellationToken cancellationToken = default) =>
        _connection.StartListeningAsync(MatterServerMessages.ReadNodes, cancellationToken);

    /// <inheritdoc />
    public Task RefreshNodeAsync(ulong nodeId, CancellationToken cancellationToken = default)
    {
        ThrowIfGroupNodeId(nodeId);

        // A node delivered before the snapshot would be followed by the older snapshot.
        _connection.ThrowIfNotListening(nameof(RefreshNodeAsync));

        // Read and handed on by the receive loop, so the node is ordered with the events.
        return _connection.SendRequestAsync(
            "get_node",
            writer => writer.WriteNumber("node_id", nodeId),
            result =>
            {
                HandleEvent(MatterServerMessages.ReadRefreshedNode(result));
                return true;
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task WriteAttributeAsync(ulong nodeId, AttributePath path, IMatterPayload value, CancellationToken cancellationToken = default)
    {
        ThrowIfGroupNodeId(nodeId);
        ArgumentNullException.ThrowIfNull(value);
        var rejection = await _connection.SendRequestAsync("write_attribute", writer =>
        {
            writer.WriteNumber("node_id", nodeId);
            writer.WriteString("attribute_path", path.ToString());
            JsonMatterValueWriter.WriteProperty(writer, "value", value, keyFieldsByTag: true);
        }, result => MatterServerMessages.ReadWriteRejection(result, nodeId, path), cancellationToken).ConfigureAwait(false);

        if (rejection is not null)
        {
            throw rejection;
        }
    }

    /// <inheritdoc />
    public async Task<MatterValue> InvokeAsync(
        ulong nodeId,
        CommandPath path,
        string commandName,
        IMatterPayload? payload = null,
        TimeSpan? timedRequestTimeout = null,
        CancellationToken cancellationToken = default)
    {
        ThrowIfGroupNodeId(nodeId);
        ArgumentException.ThrowIfNullOrEmpty(commandName);
        if (timedRequestTimeout is { } timedTimeout && (timedTimeout < MinTimedRequestTimeout || timedTimeout > MaxTimedRequestTimeout))
        {
            throw new ArgumentOutOfRangeException(nameof(timedRequestTimeout), timedTimeout, "A timed request timeout is from 1 to 65535 milliseconds; pass null for a command that is not timed.");
        }

        return await _connection.SendRequestAsync("device_command", writer =>
        {
            writer.WriteNumber("node_id", nodeId);
            writer.WriteNumber("endpoint_id", path.Endpoint);
            writer.WriteNumber("cluster_id", path.Cluster);
            writer.WriteString("command_name", commandName);
            JsonMatterValueWriter.WriteProperty(writer, "payload", payload, keyFieldsByTag: false);
            if (timedRequestTimeout is { } timeout)
            {
                writer.WriteNumber("timed_request_timeout_ms", (int)timeout.TotalMilliseconds);
            }
        }, MatterServerMessages.ReadValue, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<MatterNode> CommissionAsync(
        string code, bool networkOnly, string? threadDatasetId = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(code);
        ThrowIfEmptyId(threadDatasetId, nameof(threadDatasetId));
        return await _connection.SendRequestAsync("commission_with_code", writer =>
        {
            writer.WriteString("code", code);
            writer.WriteBoolean("network_only", networkOnly);
            if (threadDatasetId is not null)
            {
                writer.WriteString("thread_dataset_id", threadDatasetId);
            }
        }, MatterServerMessages.ReadNode, cancellationToken, withoutTimeout: true).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MatterOnboardingPayload>> ParseOnboardingPayloadAsync(string code, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(code);
        return await _connection.SendRequestAsync(
            "parse_onboarding_payload", writer => writer.WriteString("code", code), MatterServerMessages.ReadOnboardingPayloads, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task SetWifiCredentialsAsync(string ssid, string password, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(ssid);
        ArgumentException.ThrowIfNullOrEmpty(password);
        return _connection.SendRequestAsync("set_wifi_credentials", writer =>
        {
            writer.WriteString("ssid", ssid);
            writer.WriteString("credentials", password);
        }, MatterServerMessages.IgnoreResult, cancellationToken);
    }

    /// <inheritdoc />
    public Task SetThreadDatasetAsync(string dataset, string? id = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(dataset);
        ThrowIfEmptyId(id, nameof(id));
        return _connection.SendRequestAsync("set_thread_dataset", writer =>
        {
            writer.WriteString("dataset", dataset);
            if (id is not null)
            {
                writer.WriteString("id", id);
            }
        }, MatterServerMessages.IgnoreResult, cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MatterThreadCredentialSummary>> GetThreadCredentialsAsync(CancellationToken cancellationToken = default) =>
        _connection.SendRequestAsync("get_all_credentials", null, MatterServerMessages.ReadThreadCredentials, cancellationToken);

    /// <inheritdoc />
    public Task RemoveNodeAsync(ulong nodeId, CancellationToken cancellationToken = default)
    {
        ThrowIfGroupNodeId(nodeId);
        return _connection.SendRequestAsync("remove_node", writer => writer.WriteNumber("node_id", nodeId), MatterServerMessages.IgnoreResult, cancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _connection.DisposeAsync().ConfigureAwait(false);
        _events.Writer.TryComplete();
    }

    private void HandleEvent(MatterControllerEvent controllerEvent)
    {
        if (controllerEvent is MatterServerInfoUpdatedEvent serverInfoChanged)
        {
            _serverInfo = serverInfoChanged.ServerInfo;
        }

        _events.Writer.TryWrite(controllerEvent);
    }

    private void HandleConnectionLost(Exception exception) => _events.Writer.TryComplete(exception);

    private static void ThrowIfEmptyId(string? id, string parameterName)
    {
        if (id is not null && string.IsNullOrWhiteSpace(id))
        {
            throw new ArgumentException("An entry ID must not be empty; use null for the default entry.", parameterName);
        }
    }

    private static void ThrowIfGroupNodeId(ulong nodeId)
    {
        if (nodeId >= FirstGroupNodeId)
        {
            throw new ArgumentOutOfRangeException(nameof(nodeId), nodeId, "Group node IDs (0xFFFFFFFFFFFF0000 and above) are not supported.");
        }
    }
}
