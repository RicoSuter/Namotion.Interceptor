using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace Namotion.Interceptor.Modbus.Tests.Testing;

/// <summary>
/// A Modbus TCP server for one client that answers each request with the raw bytes a script returns, to test replies
/// a real server would not send: late replies, wrong lengths, split frames.
/// </summary>
internal sealed class ScriptedModbusServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stopSource = new();
    private readonly Task _serverTask;

    /// <param name="script">Returns the chunks to send for a 12-byte request, each written on its own.</param>
    public ScriptedModbusServer(Func<byte[], IEnumerable<byte[]>> script)
    {
        _listener.Start();
        _serverTask = Task.Run(() => ServeAsync(script, _stopSource.Token), CancellationToken.None);
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>
    /// Gets the requests received, in order.
    /// </summary>
    public ConcurrentQueue<byte[]> Requests { get; } = new();

    /// <summary>
    /// Creates a frame with the given transaction ID, unit and PDU, with a correct MBAP length.
    /// </summary>
    public static byte[] Frame(ushort transactionId, byte unitId, params byte[] pdu)
    {
        var length = pdu.Length + 1;
        return [(byte)(transactionId >> 8), (byte)transactionId, 0, 0, (byte)(length >> 8), (byte)length, unitId, .. pdu];
    }

    public static ushort GetTransactionId(byte[] request) => (ushort)((request[0] << 8) | request[1]);

    public async ValueTask DisposeAsync()
    {
        await _stopSource.CancelAsync();
        _listener.Stop();
        try
        {
            await _serverTask;
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
        {
            // The client or the test closed the connection.
        }

        _stopSource.Dispose();
    }

    private async Task ServeAsync(Func<byte[], IEnumerable<byte[]>> script, CancellationToken cancellationToken)
    {
        using var client = await _listener.AcceptTcpClientAsync(cancellationToken);
        var stream = client.GetStream();
        while (!cancellationToken.IsCancellationRequested)
        {
            var request = new byte[12];
            await stream.ReadExactlyAsync(request, cancellationToken);
            Requests.Enqueue(request);
            foreach (var chunk in script(request))
            {
                await stream.WriteAsync(chunk, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }
        }
    }
}
