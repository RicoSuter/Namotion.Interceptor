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
    private volatile Dictionary<string, byte[]> _resources;
    private volatile Channel<string>? _eventStream;
    private volatile bool _failsPolls;
    private volatile bool _refusesEventStream;
    private volatile bool _endsEventStreamAtOnce;
    private volatile string? _eventStreamAcceptHeader;

    private FakeHueBridge()
    {
        _resources = _payloads.Create(firstLightChanged: false);
    }

    public string HostAddress => _server.HostAddress;

    public bool FailsPolls { set => _failsPolls = value; }

    public bool RefusesEventStream { set => _refusesEventStream = value; }

    public bool EndsEventStreamAtOnce { set => _endsEventStreamAtOnce = value; }

    /// <summary>Whether the light is on in the answer to a poll.</summary>
    public bool IsLightOn { set => _resources = _payloads.Create(firstLightChanged: value); }

    public string? EventStreamAcceptHeader => _eventStreamAcceptHeader;

    public string? EventStreamAppKey => _server.Requests.Last(request => request.Path == EventStreamPath).AppKey;

    public int EventStreamRequestCount => CountRequests(EventStreamPath);

    /// <summary>The number of polls started.</summary>
    public int PollCount => CountRequests("/clip/v2/resource/zigbee_connectivity");

    public static async Task<FakeHueBridge> StartAsync()
    {
        var bridge = new FakeHueBridge();
        bridge._server = await FakeHueBridgeServer.StartAsync(
            response => response.WriteAsync($$"""{"bridgeid":"{{BridgeId}}"}"""), bridge.AnswerAsync);
        return bridge;
    }

    /// <summary>
    /// Sends a line to the connected event stream.
    /// </summary>
    public void SendLine(string line) => _eventStream!.Writer.TryWrite(line);

    /// <summary>
    /// Sends the event with which the bridge reports that the <paramref name="light"/> was switched.
    /// </summary>
    public void SendLightEvent(HueLightbulb light, bool isOn) => SendLine(
        $$$"""
        [{"creationtime":"2026-12-16T23:00:00Z","id":"{{{Guid.NewGuid()}}}","type":"update","data":[{"id":"{{{light.LightResource.Id}}}","id_v1":"/lights/1","type":"light","owner":{"rid":"{{{light.ResourceId}}}","rtype":"device"},"on":{"on":{{{(isOn ? "true" : "false")}}}}}]}]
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
        else if (_failsPolls)
        {
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        }
        else
        {
            context.Response.ContentType = "application/json";
            await context.Response.Body.WriteAsync(_resources[path]);
        }
    }

    private async Task AnswerEventStreamAsync(HttpContext context)
    {
        _eventStreamAcceptHeader = context.Request.Headers.Accept;
        if (_refusesEventStream)
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }

        var eventStream = Channel.CreateUnbounded<string>();
        if (_endsEventStreamAtOnce)
        {
            eventStream.Writer.Complete();
        }

        _eventStream = eventStream;
        await context.Response.Body.FlushAsync();
        try
        {
            await foreach (var line in eventStream.Reader.ReadAllAsync(context.RequestAborted))
            {
                await context.Response.WriteAsync(line + "\n");
                await context.Response.Body.FlushAsync();
            }
        }
        catch (IOException)
        {
            context.Abort();
        }
        catch (OperationCanceledException)
        {
            // The client closed the connection.
        }
    }
}
