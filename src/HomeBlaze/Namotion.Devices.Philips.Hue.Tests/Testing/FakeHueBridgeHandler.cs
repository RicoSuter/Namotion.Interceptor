using System.Net;
using System.Net.Http.Headers;

namespace Namotion.Devices.Philips.Hue.Tests.Testing;

/// <summary>
/// Answers the polled resource paths from preallocated bodies: poll n gets the bodies at index (n - 1) modulo their count.
/// </summary>
internal sealed class FakeHueBridgeHandler : HttpMessageHandler
{
    private readonly Dictionary<string, byte[]>[] _bodiesPerPoll;
    private int _pollCount;

    public FakeHueBridgeHandler(params Dictionary<string, byte[]>[] bodiesPerPoll)
    {
        _bodiesPerPoll = bodiesPerPoll;
    }

    /// <summary>
    /// Answers the following requests with the bodies of the next poll.
    /// </summary>
    public void StartPoll() => _pollCount++;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var bodies = _bodiesPerPoll[(_pollCount - 1) % _bodiesPerPoll.Length];
        var content = new ByteArrayContent(bodies[request.RequestUri!.AbsolutePath]);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            RequestMessage = request,
            Content = content
        });
    }
}
