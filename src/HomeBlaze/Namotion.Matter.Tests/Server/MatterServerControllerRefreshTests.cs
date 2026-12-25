using System.Text.Json.Nodes;
using Namotion.Interceptor.Testing;
using Namotion.Matter.Events;
using Namotion.Matter.Testing;

namespace Namotion.Matter.Tests.Server;

public class MatterServerControllerRefreshTests
{
    [Fact]
    public async Task WhenNodeIsRefreshedBetweenEvents_ThenItArrivesAtTheAnswersPosition()
    {
        // Arrange
        await using var session = await FakeMatterServer.StartAndConnectAsync();
        session.Server.LeaveUnansweredRequestsOpen = true;
        session.Server.Handler = request => request["command"]!.GetValue<string>() == "start_listening" ? new JsonArray() : null;
        await session.Controller.StartListeningAsync();
        var refresh = session.Controller.RefreshNodeAsync(5);
        var request = await session.Server.ReadRequestAsync("get_node");

        // Act
        await session.Server.SendEventAsync("attribute_updated", new JsonArray(5, "1/6/0", true));
        await session.Server.AnswerAsync(request, new JsonObject
        {
            ["node_id"] = 5, ["available"] = true, ["attributes"] = new JsonObject { ["1/6/0"] = false }, ["endpoint_parents"] = new JsonObject { ["1"] = 0 }
        });
        await session.Server.SendEventAsync("attribute_updated", new JsonArray(5, "1/6/0", true));
        await refresh;

        // Assert
        using var timeout = new CancellationTokenSource(TestTimeouts.Default);
        Assert.IsType<MatterAttributeUpdatedEvent>(await session.Controller.Events.ReadAsync(timeout.Token));
        var updated = Assert.IsType<MatterNodeUpdatedEvent>(await session.Controller.Events.ReadAsync(timeout.Token));
        Assert.False(updated.Node.Attributes[new AttributePath(1, 6, 0)].GetBoolean());
        Assert.IsType<MatterAttributeUpdatedEvent>(await session.Controller.Events.ReadAsync(timeout.Token));
    }

    [Fact]
    public async Task WhenRefreshAnswerCannotBeRead_ThenRequestFailsAndConnectionStays()
    {
        // Arrange
        await using var session = await FakeMatterServer.StartAndConnectAsync();
        session.Server.Handler = request => request["command"]!.GetValue<string>() switch
        {
            "start_listening" => new JsonArray(),
            "get_node" => new JsonObject { ["node_id"] = "not a number" },
            _ => null
        };
        await session.Controller.StartListeningAsync();

        // Act
        await Assert.ThrowsAsync<MatterException>(() => session.Controller.RefreshNodeAsync(5));

        // Assert
        await session.Controller.SetThreadDatasetAsync("0e080000000000010000");
        Assert.False(session.Controller.Events.Completion.IsCompleted);
    }

    [Fact]
    public async Task WhenNodeIsRefreshedBeforeListening_ThenInvalidOperationExceptionIsThrown()
    {
        // Arrange
        await using var session = await FakeMatterServer.StartAndConnectAsync();

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.Controller.RefreshNodeAsync(5));
    }
}
