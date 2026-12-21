using System.Collections.Concurrent;
using System.Net;
using System.Text;

namespace Namotion.Devices.Wallbox.Tests.Testing;

internal sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
{
    /// <summary>
    /// Answers every request with OK and the given body.
    /// </summary>
    public StubHandler(Func<HttpRequestMessage, Task<string>> respond) : this(async request => Ok(await respond(request)))
    {
    }

    /// <summary>
    /// Answers every request with OK and the given body.
    /// </summary>
    public StubHandler(Func<HttpRequestMessage, string> respond) : this(request => Task.FromResult(Ok(respond(request))))
    {
    }

    private readonly ConcurrentQueue<string> _requests = new();

    /// <summary>
    /// The requests received so far, each as the method, the URI and the body.
    /// </summary>
    public IReadOnlyList<string> Requests => [.. _requests];

    public static HttpResponseMessage Ok(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        _requests.Enqueue($"{request.Method} {request.RequestUri!.AbsoluteUri} {body}".TrimEnd());

        return await respond(request);
    }
}
