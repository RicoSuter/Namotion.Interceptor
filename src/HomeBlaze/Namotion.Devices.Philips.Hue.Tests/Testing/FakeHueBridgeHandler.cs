using System.Net;
using System.Net.Http.Headers;

namespace Namotion.Devices.Philips.Hue.Tests.Testing;

/// <summary>
/// Answers the polled resource paths from preallocated bodies, alternating between the variants per poll.
/// </summary>
internal sealed class FakeHueBridgeHandler : HttpMessageHandler
{
    private const string FirstPolledPath = "/clip/v2/resource/zigbee_connectivity";

    private readonly Dictionary<string, byte[]>[] _variants;
    private int _pollCount;

    public FakeHueBridgeHandler(params Dictionary<string, byte[]>[] variants)
    {
        _variants = variants;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        if (path == FirstPolledPath)
        {
            _pollCount++;
        }

        var content = new ByteArrayContent(_variants[_pollCount % _variants.Length][path]);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            RequestMessage = request,
            Content = content
        });
    }
}
