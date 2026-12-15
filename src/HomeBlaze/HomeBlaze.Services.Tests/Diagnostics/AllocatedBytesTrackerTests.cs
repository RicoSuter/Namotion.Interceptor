using HomeBlaze.Services.Diagnostics;
using Xunit;

namespace HomeBlaze.Services.Tests.Diagnostics;

public class AllocatedBytesTrackerTests
{
    // About 250 kB/s over a 15 s poll, and the lifetime total of a heap after some hours.
    private const long WindowBytes = 3_750_000;
    private const long HeapTotal = 1_000_000_000;

    [Fact]
    public void WhenTotalGrows_ThenReturnsTheDifference()
    {
        // Arrange
        var tracker = new AllocatedBytesTracker();

        // Act
        var bytes = tracker.ComputeAllocatedBytes(10 * HeapTotal, 10 * HeapTotal + WindowBytes);

        // Assert
        Assert.Equal(WindowBytes, bytes);
    }

    [Fact]
    public void WhenNoHeapLeftService_ThenALargeGrowthIsReported()
    {
        // Arrange
        var tracker = new AllocatedBytesTracker();

        // Act
        var bytes = tracker.ComputeAllocatedBytes(10 * HeapTotal, 12 * HeapTotal);

        // Assert
        Assert.Equal(2 * HeapTotal, bytes);
    }

    [Fact]
    public void WhenAHeapLeavesService_ThenThatWindowHasNoValueAndTheNextOnesAreExact()
    {
        // Arrange
        var tracker = new AllocatedBytesTracker();
        var total = 10 * HeapTotal;
        var afterDrop = total + WindowBytes - HeapTotal;

        // Act
        var dropWindow = tracker.ComputeAllocatedBytes(total, afterDrop);
        var nextWindows = Enumerable.Range(0, 240)
            .Select(index => tracker.ComputeAllocatedBytes(afterDrop + index * WindowBytes, afterDrop + (index + 1) * WindowBytes))
            .ToArray();

        // Assert
        Assert.Null(dropWindow);
        Assert.All(nextWindows, bytes => Assert.Equal(WindowBytes, bytes));
    }

    [Fact]
    public void WhenAHeapReturnsToService_ThenThatWindowHasNoValueAndTheNextOneIsExact()
    {
        // Arrange
        var tracker = new AllocatedBytesTracker();
        var total = 10 * HeapTotal;
        var afterDrop = total + WindowBytes - HeapTotal;
        tracker.ComputeAllocatedBytes(total, afterDrop);
        var beforeReturn = afterDrop + 100 * WindowBytes;
        tracker.ComputeAllocatedBytes(afterDrop, beforeReturn);
        var afterReturn = beforeReturn + WindowBytes + HeapTotal;

        // Act
        var returnWindow = tracker.ComputeAllocatedBytes(beforeReturn, afterReturn);
        var nextWindow = tracker.ComputeAllocatedBytes(afterReturn, afterReturn + WindowBytes);

        // Assert
        Assert.Null(returnWindow);
        Assert.Equal(WindowBytes, nextWindow);
    }

    [Fact]
    public void WhenHeapsLeaveAndReturnOneAtATime_ThenOnlyTheChangingWindowsHaveNoValue()
    {
        // Arrange
        var tracker = new AllocatedBytesTracker();
        var total = 10 * HeapTotal;
        var secondHeapTotal = HeapTotal / 2;

        // Act
        var results = new List<long?>();
        void Advance(long change)
        {
            results.Add(tracker.ComputeAllocatedBytes(total, total + change));
            total += change;
        }

        Advance(WindowBytes - HeapTotal);
        Advance(WindowBytes);
        Advance(WindowBytes - secondHeapTotal);
        Advance(WindowBytes);
        Advance(WindowBytes + secondHeapTotal);
        Advance(WindowBytes);
        Advance(WindowBytes + HeapTotal);
        Advance(WindowBytes);

        // Assert
        Assert.Equal(new long?[] { null, WindowBytes, null, WindowBytes, null, WindowBytes, null, WindowBytes }, results);
    }

    [Fact]
    public void WhenSeveralHeapsReturnAtOnce_ThenThatWindowHasNoValueAndTheNextOneIsExact()
    {
        // Arrange
        var tracker = new AllocatedBytesTracker();
        var total = 10 * HeapTotal;
        tracker.ComputeAllocatedBytes(total, total - HeapTotal);
        total -= HeapTotal;
        tracker.ComputeAllocatedBytes(total, total - 2 * HeapTotal);
        total -= 2 * HeapTotal;
        var afterReturn = total + WindowBytes + 3 * HeapTotal;

        // Act
        var returnWindow = tracker.ComputeAllocatedBytes(total, afterReturn);
        var nextWindow = tracker.ComputeAllocatedBytes(afterReturn, afterReturn + 2 * HeapTotal);

        // Assert
        Assert.Null(returnWindow);
        Assert.Equal(2 * HeapTotal, nextWindow);
    }

    [Fact]
    public void WhenMoreHeapsLeaveThanTracked_ThenForgetsTheOldestDrop()
    {
        // Arrange
        var tracker = new AllocatedBytesTracker();
        var total = 100 * HeapTotal;
        tracker.ComputeAllocatedBytes(total, total - 2 * HeapTotal);
        total -= 2 * HeapTotal;
        for (var index = 0; index < 64; index++)
        {
            tracker.ComputeAllocatedBytes(total, total - 1);
            total -= 1;
        }

        // Act
        var returnWindow = tracker.ComputeAllocatedBytes(total, total + 64);
        var growthWindow = tracker.ComputeAllocatedBytes(total + 64, total + 64 + 2 * HeapTotal);

        // Assert
        Assert.Null(returnWindow);
        Assert.Equal(2 * HeapTotal, growthWindow);
    }
}
