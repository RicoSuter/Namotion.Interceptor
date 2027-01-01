namespace Namotion.Devices.Wallbox.Tests.Testing;

internal sealed class TestHttpClientFactory : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => new();
}
