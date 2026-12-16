using HomeBlaze.Services.Diagnostics;
using Xunit;

namespace HomeBlaze.Services.Tests.Diagnostics;

public class AllocatedBytesTrackerTests
{
    // About 250 kB/s over a 15 s poll, and the lifetime total of a heap after some hours.
    private const long WindowBytes = 3_750_000;
    private const long HeapTotal = 1_000_000_000;

    [Theory]
    [InlineData(WindowBytes)]
    [InlineData(2 * HeapTotal)]
    public void WhenNoHeapLeftService_ThenReturnsTheGrowth(long growth)
    {
        // Arrange
        var tracker = new AllocatedBytesTracker();

        // Act
        var bytes = tracker.ComputeAllocatedBytes(10 * HeapTotal, 10 * HeapTotal + growth);

        // Assert
        Assert.Equal(growth, bytes);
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
    public void WhenABurstIsSmallerThanAnOutstandingDrop_ThenReturnsTheBurstAndKeepsTheDrop()
    {
        // Arrange
        var tracker = new AllocatedBytesTracker();
        var total = 10 * HeapTotal;
        var drop = HeapTotal - WindowBytes;
        tracker.ComputeAllocatedBytes(total, total - drop);
        total -= drop;
        var burst = drop - 1;

        // Act
        var burstWindow = tracker.ComputeAllocatedBytes(total, total + burst);
        total += burst;
        var returnWindow = tracker.ComputeAllocatedBytes(total, total + HeapTotal + WindowBytes);

        // Assert
        Assert.Equal(burst, burstWindow);
        Assert.Null(returnWindow);
    }

    [Fact]
    public void WhenTheGrowthEqualsTheOutstandingDrop_ThenThatWindowHasNoValueAndTheNextOneIsExact()
    {
        // Arrange
        var tracker = new AllocatedBytesTracker();
        var total = 10 * HeapTotal;
        var drop = HeapTotal - WindowBytes;
        tracker.ComputeAllocatedBytes(total, total - drop);
        total -= drop;

        // Act
        var returnWindow = tracker.ComputeAllocatedBytes(total, total + drop);
        total += drop;
        var nextWindow = tracker.ComputeAllocatedBytes(total, total + drop);

        // Assert
        Assert.Null(returnWindow);
        Assert.Equal(drop, nextWindow);
    }

    [Fact]
    public void WhenHeapsThatLeftTogetherReturnOneAtATime_ThenThePartialReturnIsReportedAsAllocated()
    {
        // Arrange: four heaps step down to three, then to one, so the second drop holds the totals of two heaps.
        var tracker = new AllocatedBytesTracker();
        var total = 10 * HeapTotal;
        tracker.ComputeAllocatedBytes(total, total + WindowBytes - HeapTotal);
        total += WindowBytes - HeapTotal;
        tracker.ComputeAllocatedBytes(total, total + WindowBytes - 2 * HeapTotal);
        total += WindowBytes - 2 * HeapTotal;

        // Act: one of the two heaps returns, which grows the count by less than their drop.
        var partialReturnWindow = tracker.ComputeAllocatedBytes(total, total + WindowBytes + HeapTotal);
        total += WindowBytes + HeapTotal;
        var nextWindow = tracker.ComputeAllocatedBytes(total, total + WindowBytes);

        // Assert
        Assert.Equal(WindowBytes + HeapTotal, partialReturnWindow);
        Assert.Equal(WindowBytes, nextWindow);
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
