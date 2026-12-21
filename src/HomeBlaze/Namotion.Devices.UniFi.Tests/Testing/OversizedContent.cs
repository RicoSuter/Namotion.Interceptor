using System.Net;
using Namotion.Devices.UniFi.Client;

namespace Namotion.Devices.UniFi.Tests.Testing;

/// <summary>
/// A body of spaces one byte larger than <see cref="GetOnlyHandler.MaxBodySize"/>, written from one shared chunk. A JSON
/// parser reads spaces without buffering them, so only the size limit ends a streamed read.
/// </summary>
internal sealed class OversizedContent(bool isLengthKnown) : HttpContent
{
    private const long Length = GetOnlyHandler.MaxBodySize + 1L;
    private static readonly byte[] Chunk = Enumerable.Repeat((byte)' ', 64 * 1024).ToArray();

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        SerializeToStreamAsync(stream, context, CancellationToken.None);

    protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
    {
        for (var remaining = Length; remaining > 0; remaining -= Chunk.Length)
        {
            await stream.WriteAsync(Chunk.AsMemory(0, (int)Math.Min(remaining, Chunk.Length)), cancellationToken);
        }
    }

    protected override bool TryComputeLength(out long length)
    {
        length = isLengthKnown ? Length : 0;
        return isLengthKnown;
    }
}
