using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Matter.Testing;

namespace Namotion.Devices.Matter.Tests;

/// <summary>
/// A fake matterjs-server with the given nodes and a running <see cref="MatterController"/> connected to it, in a
/// context with full tracking. Events are applied by the controller's own loop.
/// </summary>
internal sealed class MatterTestSession : IAsyncDisposable
{
    private int _marker;

    private MatterTestSession(FakeMatterServer server, MatterController controller)
    {
        Server = server;
        Controller = controller;
    }

    public FakeMatterServer Server { get; }

    public MatterController Controller { get; }

    public static string ReadFixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    public static JsonObject ReadFixtureNode(string name) => JsonNode.Parse(ReadFixture(name))!.AsObject();

    public static Task<MatterTestSession> StartAsync(params JsonObject[] nodes) => StartAsync(NullLogger<MatterController>.Instance, nodes);

    public static Task<MatterTestSession> StartAsync(ILogger<MatterController> logger, params JsonObject[] nodes)
        => StartAsync(logger, TimeProvider.System, nodes);

    public static async Task<MatterTestSession> StartAsync(ILogger<MatterController> logger, TimeProvider timeProvider, params JsonObject[] nodes)
    {
        var server = await FakeMatterServer.StartAsync();
        server.Handler = request => request["command"]!.GetValue<string>() == "start_listening"
            ? new JsonArray(nodes.Select(node => node.DeepClone()).ToArray())
            : null;

        var controller = new MatterController(logger) { ServerUrl = server.Url.ToString() };
        controller.Applier.TimeProvider = timeProvider;
        ((IInterceptorSubject)controller).Context.AddFallbackContext(InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry());
        await controller.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Status == HomeBlaze.Abstractions.ServiceStatus.Running, () => controller.StatusMessage);
        return new MatterTestSession(server, controller);
    }

    /// <summary>
    /// Sends an event, then a server information update as a marker, and waits until the controller applied the marker:
    /// events are applied in order, so the event was applied before.
    /// </summary>
    public async Task SendAndWaitAsync(string eventName, JsonNode data)
    {
        await Server.SendEventAsync(eventName, data);
        await WaitForMarkerAsync();
    }

    /// <summary>Waits until every event the server sent so far is applied.</summary>
    public async Task WaitForMarkerAsync()
    {
        var marker = "marker/" + Interlocked.Increment(ref _marker).ToString(CultureInfo.InvariantCulture);
        var serverInfo = FakeMatterServer.CreateServerInfo(schemaVersion: 15, minSupportedSchemaVersion: 11);
        serverInfo["sdk_version"] = marker;
        await Server.SendEventAsync("server_info_updated", serverInfo);
        await AsyncTestHelpers.WaitUntilAsync(() => Controller.ServerVersion == marker);
    }

    /// <summary>Points the controller to a server URL where nothing listens and applies it, which closes the connection.</summary>
    public Task MoveToUnreachableServerAsync()
    {
        Controller.ServerUrl = "ws://127.0.0.1:1/ws";
        return Controller.ApplyConfigurationAsync(CancellationToken.None);
    }

    public async ValueTask DisposeAsync()
    {
        await Controller.StopAsync(CancellationToken.None);
        Controller.Dispose();
        await Server.DisposeAsync();
    }
}
