using Namotion.Matter.Tests.Server;

namespace Namotion.Devices.Matter.Tests;

public class MatterSessionTests
{
    [Fact]
    public void WhenWorkStartsAfterTheSessionWasReplaced_ThenItIsCanceledAtOnce()
    {
        // Arrange
        var session = CreateSession();
        session.Replace();

        // Act
        using var work = CancellationTokenSource.CreateLinkedTokenSource(session.Replaced);

        // Assert
        Assert.True(work.IsCancellationRequested);
    }

    [Fact]
    public async Task WhenTheSessionIsReplaced_ThenItHasNoConnectionAlsoWhenOneIsPublishedLater()
    {
        // Arrange
        await using var server = await FakeMatterServer.StartAndConnectAsync();
        var replacedBefore = CreateSession();
        var replacedAfter = CreateSession();
        replacedAfter.Connection = server.Controller;
        var connection = replacedAfter.Connection;

        // Act
        replacedBefore.Replace();
        replacedBefore.Connection = server.Controller;
        replacedAfter.Replace();

        // Assert
        Assert.Same(server.Controller, connection);
        Assert.Null(replacedBefore.Connection);
        Assert.Null(replacedAfter.Connection);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void WhenTheBorderRouterUrlIsEmpty_ThenThereIsNoBorderRouter(string? url)
    {
        // Act & Assert
        Assert.Null(CreateSession(url).ThreadBorderRouterUrl);
    }

    private static MatterSession CreateSession(string? threadBorderRouterUrl = null)
        => new("ws://localhost:5580/ws", threadBorderRouterUrl, new CancellationTokenSource());
}
