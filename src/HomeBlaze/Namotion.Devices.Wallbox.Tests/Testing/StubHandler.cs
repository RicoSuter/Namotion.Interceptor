using System.Net;
using System.Text;

namespace Namotion.Devices.Wallbox.Tests.Testing;

internal sealed class StubHandler(Func<HttpRequestMessage, Task<string>> respond) : HttpMessageHandler
{
    public StubHandler(Func<HttpRequestMessage, string> respond) : this(request => Task.FromResult(respond(request)))
    {
    }

    private readonly List<string> _requests = [];

    /// <summary>
    /// The requests received so far, each as the method, the URI and the body.
    /// </summary>
    public IReadOnlyList<string> Requests => _requests;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        _requests.Add($"{request.Method} {request.RequestUri!.AbsoluteUri} {body}".TrimEnd());

        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(await respond(request), Encoding.UTF8, "application/json")
        };
    }
}
