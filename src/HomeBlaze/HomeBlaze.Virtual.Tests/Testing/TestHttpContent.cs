using System.Net;
using System.Text;

namespace HomeBlaze.Virtual.Tests.Testing;

/// <summary>A body without a known length, which runs an action on the reading thread once its text was read.</summary>
internal sealed class TestHttpContent(string text, Action? onRead = null) : HttpContent
{
    protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
    {
        await stream.WriteAsync(Encoding.UTF8.GetBytes(text));
        onRead?.Invoke();
    }

    protected override bool TryComputeLength(out long length)
    {
        length = 0;
        return false;
    }
}
