using System.Collections.Concurrent;

namespace Namotion.Devices.Wallbox.Tests.Testing;

internal sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
{
    private readonly ConcurrentQueue<HttpClient> _clients = new();

    /// <summary>
    /// The clients created so far.
    /// </summary>
    public IReadOnlyList<HttpClient> Clients => [.. _clients];

    public HttpClient CreateClient(string name)
    {
        var client = new HttpClient(handler, disposeHandler: false);
        _clients.Enqueue(client);
        return client;
    }
}
