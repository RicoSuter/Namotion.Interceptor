using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.RtspCameras.Streaming;

namespace Namotion.Devices.RtspCameras.Tests.Streaming;

public class StreamClockTests
{
    private const uint Second = 90000;

    private readonly FakeTimeProvider _timeProvider = new();
    private readonly StreamClock _clock;

    public StreamClockTests() => _clock = new StreamClock(_timeProvider);

    [Theory]
    [InlineData(1000u)]
    [InlineData(uint.MaxValue - Second / 2)]
    [InlineData(int.MaxValue - Second / 2)]
    public void WhenTimestampsIncrease_ThenTimesIncreaseByTheSameAlsoWhenTheyStartOver(uint first)
    {
        // Act
        var times = Enumerable.Range(0, 4).Select(index => _clock.GetTime(unchecked(first + (uint)index * Second))).ToArray();

        // Assert
        Assert.Equal([0, 1, 2, 3], times.Select(time => Math.Round((time - times[0]).TotalSeconds, 3)));
    }

    [Theory]
    [InlineData(5u, true)]
    [InlineData(100 * Second, true)]
    [InlineData(5u, false)]
    [InlineData(100 * Second, false)]
    public void WhenConnectionOrClockOfCameraChanges_ThenTimeIncreasesByWhatHasPassed(uint next, bool isNewConnection)
    {
        // Arrange
        var before = _clock.GetTime(50 * Second);
        _timeProvider.Advance(TimeSpan.FromSeconds(4));

        // Act
        if (isNewConnection)
        {
            _clock.Restart();
        }

        var times = new[] { _clock.GetTime(next), _clock.GetTime(next + Second) };

        // Assert
        Assert.Equal([4, 5], times.Select(time => Math.Round((time - before).TotalSeconds, 3)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(9)]
    public void WhenCameraSetsItsClockBack_ThenTimeIncreasesByWhatHasPassed(int seconds)
    {
        // Arrange
        var before = _clock.GetTime(50 * Second);
        _timeProvider.Advance(TimeSpan.FromSeconds(1));

        // Act
        var next = (uint)(50 - seconds) * Second;
        var times = new[] { _clock.GetTime(next), _clock.GetTime(next + Second) };

        // Assert
        Assert.Equal([1, 2], times.Select(time => Math.Round((time - before).TotalSeconds, 3)));
    }

    [Fact]
    public void WhenClockRunsForYears_ThenTimeStillIncreasesByWhatHasPassed()
    {
        // Arrange
        var before = _clock.GetTime(0);
        _timeProvider.Advance(TimeSpan.FromDays(10 * 365));

        // Act
        var after = _clock.GetTime(100 * Second);

        // Assert
        Assert.Equal(10 * 365, (after - before).TotalDays, precision: 3);
    }

    [Fact]
    public void WhenTimestampRepeatsOrGoesBack_ThenTimeStillIncreasesAndDoesNotDrift()
    {
        // Act
        var times = new[] { 0u, Second, Second / 2, Second / 2, 3 * Second / 2 }.Select(_clock.GetTime).ToArray();

        // Assert
        Assert.Equal(times.Order().Distinct(), times);
        Assert.Equal([0, 1, 1, 1, 1.5], times.Select(time => Math.Round((time - times[0]).TotalSeconds, 3)));
    }
}
