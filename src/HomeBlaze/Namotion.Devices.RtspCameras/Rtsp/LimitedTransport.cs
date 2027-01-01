using System.Net.Sockets;
using Rtsp;

namespace Namotion.Devices.RtspCameras.Rtsp;

/// <summary>The TCP connection of SharpRTSP to a camera, read through a <see cref="LimitedStream"/>.</summary>
internal sealed class LimitedTransport : RtspTcpTransport
{
    private LimitedTransport(TcpClient client, Action onClosed)
        : base(client) => Stream = new LimitedStream(client.GetStream(), onClosed);

    public LimitedStream Stream { get; }

    public override Stream GetStream() => Stream;

    /// <summary>Connects to the host and port of the address.</summary>
    /// <exception cref="SocketException">The camera cannot be reached.</exception>
    /// <exception cref="OperationCanceledException">Also when the timeout has passed.</exception>
    public static async Task<LimitedTransport> ConnectAsync(
        RtspConnectionOptions options, Action onClosed, TimeSpan timeout, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        using var timeoutSource = new CancellationTokenSource(timeout, timeProvider);
        using var connecting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);

        // The timeout of a write matters when a camera sends video for hours but does not read the requests in between.
        var client = new TcpClient { NoDelay = true, SendTimeout = (int)timeout.TotalMilliseconds };
        try
        {
            await client.ConnectAsync(options.Url.IdnHost, options.Port, connecting.Token).ConfigureAwait(false);
            return new LimitedTransport(client, onClosed);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }
}
