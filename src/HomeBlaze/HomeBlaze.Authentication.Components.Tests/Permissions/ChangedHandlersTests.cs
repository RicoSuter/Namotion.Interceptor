using HomeBlaze.Authentication.Components.Permissions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace HomeBlaze.Authentication.Components.Tests.Permissions;

public class ChangedHandlersTests
{
    private readonly ChangedHandlers _handlers = new();
    private readonly List<string> _calls = [];

    private void Raise() => _handlers.Raise(NullLogger.Instance, "Test");

    [Fact]
    public void WhenHandlersAreRemoved_ThenTheOthersRunInTheOrderTheyWereAdded()
    {
        // Arrange
        void First() => _calls.Add("first");
        void Second() => _calls.Add("second");
        void Third() => _calls.Add("third");
        _handlers.Add(First);
        _handlers.Add(Second);
        _handlers.Add(Third);

        // Act
        _handlers.Remove(Second);
        _handlers.Remove(Second);
        Raise();

        // Assert
        Assert.Equal(["first", "third"], _calls);
    }

    [Fact]
    public void WhenAHandlerIsAddedTwiceAndRemovedOnce_ThenItStillRunsOnce()
    {
        // Arrange
        void Handler() => _calls.Add("handler");
        _handlers.Add(Handler);
        _handlers.Add(Handler);

        // Act
        _handlers.Remove(Handler);
        Raise();

        // Assert
        Assert.Equal(["handler"], _calls);
    }

    [Fact]
    public void WhenAHandlerRemovesAndAddsHandlers_ThenTheRunningRaiseIsNotAffected()
    {
        // Arrange
        void Last() => _calls.Add("last");
        void Added() => _calls.Add("added");
        _handlers.Add(() =>
        {
            _handlers.Remove(Last);
            _handlers.Add(Added);
        });
        _handlers.Add(Last);

        // Act
        Raise();
        var callsOfTheFirst = _calls.ToArray();
        _calls.Clear();
        Raise();

        // Assert
        Assert.Equal(["last"], callsOfTheFirst);
        Assert.Equal(["added"], _calls);
    }

    [Fact]
    public void WhenManyHandlersAreRemoved_ThenNothingIsAllocated()
    {
        // Arrange
        var handlers = Enumerable.Range(0, 1_000).Select(index => (Action)(() => _calls.Add($"{index}"))).ToArray();
        foreach (var handler in handlers)
        {
            _handlers.Add(handler);
        }

        _handlers.Remove(handlers[0]);

        // Act
        var before = GC.GetAllocatedBytesForCurrentThread();
        foreach (var handler in handlers)
        {
            _handlers.Remove(handler);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Raise();

        // Assert: a delegate would copy the remaining handlers for each, about 4 MB.
        Assert.InRange(allocated, 0, 10_000);
        Assert.Empty(_calls);
    }
}
