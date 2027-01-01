using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http;

namespace Namotion.Devices.Philips.Hue.Tests.Testing;

/// <summary>
/// A fake bridge with one light, whose polls and event stream the test controls.
/// </summary>
internal sealed class FakeHueBridge : IAsyncDisposable
{
    public const string BridgeId = "001788fffe1a2b3c";

    private const string EventStreamPath = "/eventstream/clip/v2";

    private readonly HueBridgePayloads _payloads = new(
        lightCount: 1, roomCount: 0, zoneCount: 0, buttonDeviceCount: 0, buttonsPerDevice: 0, motionSensorCount: 0);

    private FakeHueBridgeServer _server = null!;
    private volatile Channel<string>? _eventStream;

    public string HostAddress => _server.HostAddress;

    public bool FailsPolls { private get; set; }

    public bool RefusesEventStream { private get; set; }

    /// <summary>Whether the bridge accepts the request for the event stream and never answers it.</summary>
    public bool IgnoresEventStream { private get; set; }

    /// <summary>Whether the light is on in the answer to a poll.</summary>
    public bool IsLightOn { private get; set; }

    public string? EventStreamAppKey => _server.Requests.Last(request => request.Path == EventStreamPath).AppKey;

    public int EventStreamRequestCount => CountRequests(EventStreamPath);

    /// <summary>The connection of each request for the event stream.</summary>
    public ConcurrentQueue<string> EventStreamConnectionIds { get; } = new();

    /// <summary>The number of polls started.</summary>
    public int PollCount => CountRequests("/clip/v2/resource/zigbee_connectivity");

    public static async Task<FakeHueBridge> StartAsync()
    {
        var bridge = new FakeHueBridge();
        bridge._server = await FakeHueBridgeServer.StartAsync(
            response => response.WriteAsync($$"""{"bridgeid":"{{BridgeId}}"}"""), answerOther: bridge.AnswerAsync);
        return bridge;
    }

    /// <summary>
    /// Sends a message with the <paramref name="data"/> to the connected event stream.
    /// </summary>
    public void SendData(string data) => _eventStream!.Writer.TryWrite($"id: 1771286400:0\ndata: {data}\n\n");

    /// <summary>
    /// Sends the event with which the bridge reports that the <paramref name="light"/> was switched on.
    /// </summary>
    public void SendLightOnEvent(HueLightbulb light) => SendData(
        $$$"""
        [{"creationtime":"2026-12-16T23:00:00Z","id":"{{{Guid.NewGuid()}}}","type":"update","data":[{"id":"{{{light.LightResource.Id}}}","id_v1":"/lights/1","type":"light","owner":{"rid":"{{{light.ResourceId}}}","rtype":"device"},"on":{"on":true}}]}]
        """);

    /// <summary>
    /// Ends the connected event stream, as a complete response or by closing the connection within it.
    /// </summary>
    public void EndEventStream(bool isAborted = false) =>
        _eventStream!.Writer.Complete(isAborted ? new IOException("Aborted by the test.") : null);

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    private int CountRequests(string path) => _server.Requests.Count(request => request.Path == path);

    private async Task AnswerAsync(HttpContext context)
    {
        var path = context.Request.Path.Value!;
        if (path == EventStreamPath)
        {
            await AnswerEventStreamAsync(context);
        }
        else if (FailsPolls)
        {
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        }
        else
        {
            context.Response.ContentType = "application/json";
            await context.Response.Body.WriteAsync(_payloads.Create(firstLightChanged: IsLightOn)[path]);
        }
    }

    private async Task AnswerEventStreamAsync(HttpContext context)
    {
        EventStreamConnectionIds.Enqueue(context.Connection.Id);

        if (IgnoresEventStream)
        {
            await Task.Delay(Timeout.Infinite, context.RequestAborted);
        }

        // What a bridge answers without this header is not documented.
        if (RefusesEventStream || context.Request.Headers.Accept != "text/event-stream")
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }

        var eventStream = Channel.CreateUnbounded<string>();
        _eventStream = eventStream;
        await context.Response.WriteAsync(": hi\n\n");
        await context.Response.Body.FlushAsync();

        // An exception, as of EndEventStream, closes the connection within the response.
        await foreach (var message in eventStream.Reader.ReadAllAsync(context.RequestAborted))
        {
            await context.Response.WriteAsync(message);
            await context.Response.Body.FlushAsync();
        }
    }
}
