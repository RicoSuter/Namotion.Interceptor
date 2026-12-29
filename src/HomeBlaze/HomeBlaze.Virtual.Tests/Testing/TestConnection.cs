namespace HomeBlaze.Virtual.Tests.Testing;

/// <summary>A connection to a server without a network: gives the response and ignores what is sent.</summary>
internal sealed class TestConnection(byte[] response) : MemoryStream(response, writable: false)
{
    public override bool CanWrite => true;

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        // The response does not depend on the request.
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
}
