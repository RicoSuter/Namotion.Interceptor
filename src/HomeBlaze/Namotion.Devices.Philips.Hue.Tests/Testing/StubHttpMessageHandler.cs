using System.Net;
using System.Text;

namespace Namotion.Devices.Philips.Hue.Tests.Testing;

/// <summary>
/// Answers every request with the status and body the test sets.
/// </summary>
internal sealed class StubHttpMessageHandler : HttpMessageHandler
{
    public HttpStatusCode StatusCode { get; set; } = HttpStatusCode.OK;

    public string Body { get; set; } = """{"errors":[],"data":[]}""";

    public string MediaType { get; set; } = "application/json";

    public static HttpClient CreateClient(StubHttpMessageHandler handler) =>
        new(handler) { BaseAddress = new Uri("https://127.0.0.1/") };

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(new HttpResponseMessage(StatusCode)
        {
            RequestMessage = request,
            Content = new StringContent(Body, Encoding.UTF8, MediaType)
        });
}
