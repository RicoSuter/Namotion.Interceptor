namespace Namotion.Devices.Wallbox.Tests.Testing;

internal sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
{
    /// <summary>
    /// The clients created so far.
    /// </summary>
    public List<HttpClient> Clients { get; } = [];

    public HttpClient CreateClient(string name)
    {
        var client = new HttpClient(handler, disposeHandler: false);
        Clients.Add(client);
        return client;
    }
}
