using System.Net;
using System.Text;

namespace Namotion.Devices.UniFi.Tests.Testing;

/// <summary>A body that can only be read as a stream; buffering it fails.</summary>
internal sealed class StreamOnlyContent(string body) : HttpContent
{
    private readonly byte[] _bytes = Encoding.UTF8.GetBytes(body);

    protected override Task<Stream> CreateContentReadStreamAsync(CancellationToken cancellationToken) =>
        Task.FromResult<Stream>(new MemoryStream(_bytes, writable: false));

    protected override Task<Stream> CreateContentReadStreamAsync() => CreateContentReadStreamAsync(CancellationToken.None);

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        Task.FromException(new InvalidOperationException("The body must be streamed, not buffered."));

    protected override bool TryComputeLength(out long length)
    {
        length = _bytes.Length;
        return true;
    }
}
