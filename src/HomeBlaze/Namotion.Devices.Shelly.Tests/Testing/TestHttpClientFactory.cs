namespace Namotion.Devices.Shelly.Tests.Testing;

/// <summary>
/// Shares one pooling handler between its clients, like the factory of the application.
/// </summary>
internal sealed class TestHttpClientFactory : IHttpClientFactory, IDisposable
{
    private readonly SocketsHttpHandler _handler = new();

    public HttpClient CreateClient(string name) => new(_handler, disposeHandler: false);

    public void Dispose() => _handler.Dispose();
}
