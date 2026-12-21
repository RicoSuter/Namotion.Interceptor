using System.IO.Pipelines;
using System.Net;

namespace Namotion.Devices.UniFi.Tests.Testing;

/// <summary>
/// A body whose bytes never arrive; reading it ends only by cancellation. Read as a stream, it is opened at once, as the
/// body of a network response is, and a read of the stream waits.
/// </summary>
internal sealed class StalledContent : HttpContent
{
    private readonly Pipe _pipe = new();

    protected override Task<Stream> CreateContentReadStreamAsync(CancellationToken cancellationToken) =>
        Task.FromResult(_pipe.Reader.AsStream());

    protected override Task<Stream> CreateContentReadStreamAsync() => CreateContentReadStreamAsync(CancellationToken.None);

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        SerializeToStreamAsync(stream, context, CancellationToken.None);

    protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        throw new InvalidOperationException("A stalled body ends only by cancellation.");
    }

    protected override bool TryComputeLength(out long length)
    {
        length = 0;
        return false;
    }
}
