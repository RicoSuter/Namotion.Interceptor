using System.Net;
using HomeBlaze.Abstractions.Discovery;

namespace HomeBlaze.E2E.Tests.Infrastructure;

/// <summary>Uses no network. Nothing answers, except to a multicast request while a test sets <see cref="MulticastAnswers"/>.</summary>
internal sealed class TestUdpDiscovery : IUdpDiscovery
{
    /// <summary>The answers to every multicast request. The test that sets them empties them again.</summary>
    public IReadOnlyList<UdpDatagram> MulticastAnswers { get; set; } = [];

    public IAsyncEnumerable<UdpDatagram> BroadcastAsync(int port, ReadOnlyMemory<byte> request, TimeSpan window, CancellationToken cancellationToken) =>
        AsyncEnumerable.Empty<UdpDatagram>();

    public IAsyncEnumerable<UdpDatagram> MulticastAsync(
        IPAddress group, int port, ReadOnlyMemory<byte> request, TimeSpan window, CancellationToken cancellationToken) =>
        MulticastAnswers.ToAsyncEnumerable();

    public IAsyncEnumerable<UdpDatagram> ListenAsync(int port, TimeSpan window, CancellationToken cancellationToken) =>
        AsyncEnumerable.Empty<UdpDatagram>();
}
