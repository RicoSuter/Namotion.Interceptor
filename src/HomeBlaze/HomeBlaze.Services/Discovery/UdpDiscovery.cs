using System.Buffers;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using HomeBlaze.Abstractions.Discovery;
using Microsoft.Extensions.Logging;

namespace HomeBlaze.Services.Discovery;

/// <summary>
/// Exchanges UDP datagrams over IPv4. A broadcast is sent to the broadcast address of the subnet of each adapter that
/// <see cref="NetworkAdapters"/> lists, so it leaves on every adapter rather than only on that of the default route,
/// or to <see cref="IPAddress.Broadcast"/> when no listed adapter has a subnet broadcast address. A multicast request is
/// sent on each listed adapter, or on the one the system chooses when none is listed.
/// </summary>
internal sealed class UdpDiscovery : IUdpDiscovery
{
    internal const int MaximumDatagrams = 512;
    internal const int MaximumDatagramLength = 1024;
    internal const int MaximumMulticastDatagramLength = 8192;
    internal static readonly TimeSpan MaximumWindow = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan RepeatDelay = TimeSpan.FromSeconds(1);
    private static readonly IPEndPoint AnyEndPoint = new(IPAddress.Any, 0);

    private readonly ILogger<UdpDiscovery> _logger;

    public UdpDiscovery(ILogger<UdpDiscovery> logger)
    {
        _logger = logger;
    }

    /// <param name="EndPoint">The address and port to send to.</param>
    /// <param name="Adapter">The address of the adapter to send a multicast on, or null to let the system choose.</param>
    private readonly record struct Target(IPEndPoint EndPoint, IPAddress? Adapter = null);

    public IAsyncEnumerable<UdpDatagram> BroadcastAsync(int port, ReadOnlyMemory<byte> request, TimeSpan window, CancellationToken cancellationToken)
    {
        ValidatePort(port);
        ValidateWindow(window);
        ValidateRequest(request);

        var broadcastAddresses = NetworkAdapters.GetIPv4BroadcastAddresses();
        Target[] targets = broadcastAddresses.Count == 0
            ? [new Target(new IPEndPoint(IPAddress.Broadcast, port))]
            : [.. broadcastAddresses.Select(address => new Target(new IPEndPoint(address, port)))];
        return RequestCoreAsync(targets, port, request.ToArray(), MaximumDatagramLength, window, cancellationToken);
    }

    public IAsyncEnumerable<UdpDatagram> MulticastAsync(
        IPAddress group, int port, ReadOnlyMemory<byte> request, TimeSpan window, CancellationToken cancellationToken) =>
        MulticastAsync(group, port, request, NetworkAdapters.GetMulticastIPv4Addresses(), window, cancellationToken);

    internal IAsyncEnumerable<UdpDatagram> MulticastAsync(
        IPAddress group, int port, ReadOnlyMemory<byte> request, IReadOnlyList<IPAddress> adapterAddresses, TimeSpan window,
        CancellationToken cancellationToken)
    {
        if (group.AddressFamily != AddressFamily.InterNetwork || group.GetAddressBytes()[0] is < 224 or > 239)
        {
            throw new ArgumentOutOfRangeException(nameof(group), group, "The group must be an IPv4 multicast address.");
        }

        ValidatePort(port);
        ValidateWindow(window);
        ValidateRequest(request);

        var endPoint = new IPEndPoint(group, port);
        Target[] targets = adapterAddresses.Count == 0
            ? [new Target(endPoint)]
            : [.. adapterAddresses.Select(address => new Target(endPoint, address))];
        return RequestCoreAsync(targets, port, request.ToArray(), MaximumMulticastDatagramLength, window, cancellationToken);
    }

    public IAsyncEnumerable<UdpDatagram> ListenAsync(int port, TimeSpan window, CancellationToken cancellationToken)
    {
        ValidatePort(port);
        ValidateWindow(window);
        return ListenCoreAsync(port, window, cancellationToken);
    }

    private async IAsyncEnumerable<UdpDatagram> RequestCoreAsync(
        Target[] targets, int port, byte[] request, int maximumLength, TimeSpan window,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var socket = await OpenRequestSocketAsync(request, targets, port, cancellationToken);
        if (socket is null)
        {
            yield break;
        }

        using var windowSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        windowSource.CancelAfter(window);
        try
        {
            _ = RepeatRequestAsync(socket, request, targets, windowSource.Token);
            await foreach (var datagram in ReceiveAsync(socket, port, maximumLength, windowSource.Token))
            {
                yield return datagram;
            }
        }
        finally
        {
            // Stops the repeated request also when the caller stops early; it tolerates the disposal of the socket.
            await windowSource.CancelAsync();
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    private async IAsyncEnumerable<UdpDatagram> ListenCoreAsync(
        int port, TimeSpan window, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var socket = OpenListeningSocket(port);
        using var windowSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        windowSource.CancelAfter(window);
        await foreach (var datagram in ReceiveAsync(socket, port, MaximumDatagramLength, windowSource.Token))
        {
            yield return datagram;
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <returns>A socket that sent the request to at least one target, or null when it could not be sent.</returns>
    private async Task<Socket?> OpenRequestSocketAsync(
        byte[] request, Target[] targets, int port, CancellationToken cancellationToken)
    {
        Socket? socket = null;
        try
        {
            socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { EnableBroadcast = true };
            socket.Bind(AnyEndPoint);

            var failure = await SendToAllAsync(socket, request, targets, cancellationToken);
            if (failure is null)
            {
                return socket;
            }

            socket.Dispose();
            _logger.LogDebug(failure, "The UDP request to port {Port} could not be sent.", port);
            return null;
        }
        catch (SocketException exception)
        {
            socket?.Dispose();
            _logger.LogDebug(exception, "The UDP request to port {Port} could not be sent.", port);
            return null;
        }
        catch
        {
            socket?.Dispose();
            throw;
        }
    }

    /// <exception cref="SocketException">The port could not be bound.</exception>
    private static Socket OpenListeningSocket(int port)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            // Takes effect only when set before binding.
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            socket.Bind(new IPEndPoint(IPAddress.Any, port));
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static async Task RepeatRequestAsync(
        Socket socket, byte[] request, Target[] targets, CancellationToken cancellationToken)
    {
        // Runs unobserved next to the receive loop, which disposes the socket when it ends, so every failure ends it
        // quietly.
        try
        {
            await Task.Delay(RepeatDelay, cancellationToken);
            await SendToAllAsync(socket, request, targets, cancellationToken);
        }
        catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException)
        {
        }
    }

    /// <returns>Null when the request was sent to at least one target, otherwise the first failure.</returns>
    private static async Task<SocketException?> SendToAllAsync(
        Socket socket, byte[] request, Target[] targets, CancellationToken cancellationToken)
    {
        SocketException? firstFailure = null;
        var sentCount = 0;
        foreach (var target in targets)
        {
            try
            {
                if (target.Adapter is not null)
                {
                    socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, target.Adapter.GetAddressBytes());
                }

                await socket.SendToAsync(request, SocketFlags.None, target.EndPoint, cancellationToken);
                sentCount++;
            }
            catch (SocketException exception)
            {
                // Another adapter can still send.
                firstFailure ??= exception;
            }
        }

        return sentCount > 0 ? null : firstFailure;
    }

    private async IAsyncEnumerable<UdpDatagram> ReceiveAsync(
        Socket socket, int port, int maximumLength, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // One byte longer than the limit: where the platform cuts an overlong datagram to the buffer instead of failing
        // the receive, the cut datagram still shows as overlong.
        var bufferLength = maximumLength + 1;

        // Every datagram is copied out before it is yielded, so the pooled buffer never leaves this method.
        var buffer = ArrayPool<byte>.Shared.Rent(bufferLength);
        try
        {
            var senderAddress = new SocketAddress(AddressFamily.InterNetwork);
            for (var datagramCount = 0; datagramCount < MaximumDatagrams; datagramCount++)
            {
                var length = await ReceiveOneAsync(socket, buffer.AsMemory(0, bufferLength), senderAddress, port, cancellationToken);
                if (length < 0)
                {
                    break;
                }

                if (length <= maximumLength)
                {
                    var sender = ((IPEndPoint)AnyEndPoint.Create(senderAddress)).Address;
                    yield return new UdpDatagram(buffer.AsSpan(0, length).ToArray(), sender);
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <returns>
    /// The length of the received datagram, that of the whole buffer for one to skip, or -1 when receiving ended.
    /// </returns>
    private async Task<int> ReceiveOneAsync(
        Socket socket, Memory<byte> buffer, SocketAddress senderAddress, int port, CancellationToken cancellationToken)
    {
        try
        {
            return await socket.ReceiveFromAsync(buffer, SocketFlags.None, senderAddress, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The window ended, or the caller canceled, which the public enumerations rethrow.
            return -1;
        }
        catch (SocketException exception) when (exception.SocketErrorCode is SocketError.MessageSize or SocketError.ConnectionReset)
        {
            // An overlong datagram, or on Windows the ICMP answer to an earlier send; neither ends the exchange.
            return buffer.Length;
        }
        catch (SocketException exception)
        {
            _logger.LogDebug(exception, "Receiving the UDP datagrams for port {Port} failed.", port);
            return -1;
        }
    }

    private static void ValidatePort(int port)
    {
        if (port is < 1 or > IPEndPoint.MaxPort)
        {
            throw new ArgumentOutOfRangeException(nameof(port), port, $"The port must be from 1 to {IPEndPoint.MaxPort}.");
        }
    }

    private static void ValidateRequest(ReadOnlyMemory<byte> request)
    {
        if (request.Length is 0 or > MaximumDatagramLength)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request), request.Length, $"The request must be from 1 to {MaximumDatagramLength} bytes long.");
        }
    }

    private static void ValidateWindow(TimeSpan window)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(window, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(window, MaximumWindow);
    }
}
