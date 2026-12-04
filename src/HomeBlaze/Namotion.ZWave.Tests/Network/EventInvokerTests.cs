using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Testing;
using Namotion.ZWave.Network;
using Namotion.ZWave.Tests.Testing;

namespace Namotion.ZWave.Tests.Network;

public class EventInvokerTests
{
    [Fact]
    public void WhenAHandlerThrows_ThenItIsLoggedAndTheNextHandlersStillRun()
    {
        // Arrange
        var logger = new RecordingLogger();
        var received = new List<string>();
        EventHandler<string>? handler = null;
        handler += (_, args) => received.Add("first " + args);
        handler += (_, _) => throw new InvalidOperationException("The handler failed.");
        handler += (_, args) => received.Add("third " + args);

        // Act
        EventInvoker.Raise(handler, this, "event", logger);

        // Assert
        Assert.Equal(["first event", "third event"], received);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.IsType<InvalidOperationException>(entry.Exception);
    }

    [Fact]
    public void WhenAHandlerThrowsAndTheLoggerThrowsToo_ThenTheNextHandlersStillRun()
    {
        // Arrange
        var logger = new ThrowingLogger(LogLevel.Warning);
        var received = new List<string>();
        EventHandler<string>? handler = null;
        handler += (_, _) => throw new InvalidOperationException("The handler failed.");
        handler += (_, args) => received.Add(args);

        // Act
        EventInvoker.Raise(handler, this, "event", logger);

        // Assert
        Assert.Equal(["event"], received);
    }

    [Fact]
    public void WhenThereIsNoHandler_ThenNothingHappens()
    {
        // Arrange
        var logger = new RecordingLogger();

        // Act
        EventInvoker.Raise<string>(null, this, "event", logger);

        // Assert
        Assert.Empty(logger.Entries);
    }
}
