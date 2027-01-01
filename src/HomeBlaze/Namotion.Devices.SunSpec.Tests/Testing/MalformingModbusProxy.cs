using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace Namotion.Devices.SunSpec.Tests.Testing;

/// <summary>
/// A Modbus TCP proxy in front of a test server that shortens the replies to reads overlapping one range by one
/// register while keeping their frames well formed, like a device whose registers do not match the definition.
/// </summary>
internal sealed class MalformingModbusProxy : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stopSource = new();
    private readonly ConcurrentDictionary<ushort, bool> _isMalformedByTransactionId = new();
    private readonly int _upstreamPort;
    private readonly int _start;
    private readonly int _end;
    private readonly Task _acceptTask;

    public MalformingModbusProxy(int upstreamPort, int start, int end)
    {
        _upstreamPort = upstreamPort;
        _start = start;
        _end = end;
        _listener.Start();
        _acceptTask = Task.Run(() => AcceptAsync(_stopSource.Token), CancellationToken.None);
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public async ValueTask DisposeAsync()
    {
        await _stopSource.CancelAsync();
        _listener.Stop();
        try
        {
            await _acceptTask;
        }
        catch (Exception exception) when (exception is OperationCanceledException or SocketException or InvalidOperationException)
        {
            // Stopping the listener ends the accept loop.
        }

        _stopSource.Dispose();
    }

    private async Task AcceptAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var client = await _listener.AcceptTcpClientAsync(cancellationToken);
            _ = Task.Run(() => ForwardAsync(client, cancellationToken), CancellationToken.None);
        }
    }

    private async Task ForwardAsync(TcpClient client, CancellationToken cancellationToken)
    {
        using (client)
        using (var upstream = new TcpClient())
        {
            try
            {
                await upstream.ConnectAsync(IPAddress.Loopback, _upstreamPort, cancellationToken);
                var requests = ForwardRequestsAsync(client.GetStream(), upstream.GetStream(), cancellationToken);
                var replies = ForwardRepliesAsync(upstream.GetStream(), client.GetStream(), cancellationToken);
                await Task.WhenAny(requests, replies);
            }
            catch (Exception exception) when (exception is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
            {
                // Either side closed the connection.
            }
        }
    }

    private async Task ForwardRequestsAsync(NetworkStream client, NetworkStream upstream, CancellationToken cancellationToken)
    {
        var request = new byte[12];
        while (!cancellationToken.IsCancellationRequested)
        {
            await client.ReadExactlyAsync(request, cancellationToken);
            var address = BinaryPrimitives.ReadUInt16BigEndian(request.AsSpan(8));
            var quantity = BinaryPrimitives.ReadUInt16BigEndian(request.AsSpan(10));
            _isMalformedByTransactionId[BinaryPrimitives.ReadUInt16BigEndian(request)] = address < _end && address + quantity > _start;
            await upstream.WriteAsync(request, cancellationToken);
        }
    }

    private async Task ForwardRepliesAsync(NetworkStream upstream, NetworkStream client, CancellationToken cancellationToken)
    {
        var header = new byte[7];
        while (!cancellationToken.IsCancellationRequested)
        {
            await upstream.ReadExactlyAsync(header, cancellationToken);
            var pdu = new byte[BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(4)) - 1];
            await upstream.ReadExactlyAsync(pdu, cancellationToken);

            // A data reply keeps its byte count but loses its last register, so only the byte count gives it away.
            if (_isMalformedByTransactionId.TryRemove(BinaryPrimitives.ReadUInt16BigEndian(header), out var isMalformed) &&
                isMalformed && pdu[0] < 0x80 && pdu.Length >= 4)
            {
                pdu = pdu[..^2];
                BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(4), (ushort)(pdu.Length + 1));
            }

            await client.WriteAsync(header, cancellationToken);
            await client.WriteAsync(pdu, cancellationToken);
        }
    }
}
