using System.Text.Json.Nodes;
using Namotion.Matter.Server;

namespace Namotion.Matter.Tests.Server;

/// <summary>A fake server with a connected controller and, once it listens, the nodes; disposes the controller and the server.</summary>
public sealed class FakeMatterServerSession(FakeMatterServer server, MatterServerController controller) : IAsyncDisposable
{
    public FakeMatterServer Server { get; } = server;

    public MatterServerController Controller { get; } = controller;

    public IReadOnlyList<MatterNode> Nodes { get; set; } = [];

    /// <summary>
    /// Waits until the requests started before are sent completely, so a time provider can be advanced without
    /// reaching their send timeout: sends run one at a time, and this sends and answers one more request. It reads
    /// and skips the requests before it from <see cref="FakeMatterServer.Requests"/>.
    /// </summary>
    public async Task WaitForEarlierSendsAsync()
    {
        var parse = Controller.ParseOnboardingPayloadAsync("34970112332");
        var request = await Server.ReadRequestAsync("parse_onboarding_payload");
        await Server.AnswerAsync(request, new JsonObject { ["type"] = "manual", ["setup_pin_code"] = 20202021 });
        await parse;
    }

    public async ValueTask DisposeAsync()
    {
        await Controller.DisposeAsync();
        await Server.DisposeAsync();
    }
}
