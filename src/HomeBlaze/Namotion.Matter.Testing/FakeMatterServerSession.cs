using Namotion.Matter.Server;

namespace Namotion.Matter.Testing;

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
        var marker = Controller.SetThreadDatasetAsync("0e080000000000010000");
        var request = await Server.ReadRequestAsync("set_thread_dataset");

        // Answered here unless the server already answered it; a second answer is ignored.
        await Server.AnswerAsync(request, null);
        await marker;
    }

    public async ValueTask DisposeAsync()
    {
        await Controller.DisposeAsync();
        await Server.DisposeAsync();
    }
}
