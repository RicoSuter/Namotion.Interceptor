using HomeBlaze.Energy.Control.Steering;
using HomeBlaze.Energy.Loads.Setpoints;
using Microsoft.Extensions.Time.Testing;

namespace HomeBlaze.Energy.Tests.Control.Steering;

public class RetryRuleTests
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    private readonly FakeTimeProvider _time = new();
    private readonly RetryRule _rule;

    public RetryRuleTests()
    {
        _rule = new RetryRule(_time);
    }

    [Theory]
    [InlineData(false, new[] { 1, 2, 4, 8, 16, 30, 30 })]
    [InlineData(true, new[] { 1, 2, 4, 8, 10, 10, 10 })]
    public void WhenCallsFail_ThenEachWaitsLonger(bool isGivingBack, int[] minutes)
    {
        // Act
        var waits = minutes.Select(_ =>
        {
            Add(isFailed: true);
            return GetWait(isGivingBack);
        }).ToArray();

        // Assert
        Assert.Equal(minutes, waits);
    }

    [Fact]
    public void WhenTheSameSetpointIsNeededAgainAndAgain_ThenEachWaitsLonger()
    {
        // Act
        Add(isRepeated: false);
        var waits = Enumerable.Range(0, 3).Select(_ =>
        {
            var wait = GetWait();
            Add(isRepeated: true);
            return wait;
        }).ToArray();

        // Assert
        Assert.Equal([1, 2, 4], waits);
        _time.Advance(TimeSpan.FromMinutes(31));
        Add(isRepeated: true);
        Assert.Equal(1, GetWait());
    }

    [Fact]
    public void WhenAnotherSetpointIsAsked_ThenOnlyTheChangeIntervalCounts()
    {
        // Arrange
        Add(isRepeated: true);
        Add(isRepeated: true);

        // Act & Assert
        Assert.False(_rule.AllowsChange(TimeSpan.Zero));
        _time.Advance(Minute);
        Assert.True(_rule.AllowsChange(TimeSpan.Zero));
        Assert.False(_rule.AllowsChange(TimeSpan.FromMinutes(5)));
    }

    [Fact]
    public void WhenACallSentNothing_ThenItDoesNotCount()
    {
        // Act
        _rule.Add(new LoadCallResult(LoadSetpoint.Off, _time.GetUtcNow(), WasSent: false, Error: null), isRepeated: true);

        // Assert
        Assert.Null(_rule.SinceLastSent);
        Assert.True(_rule.AllowsChange(Minute));
    }

    [Theory]
    [InlineData(-20, true)]
    [InlineData(-90, false)]
    [InlineData(600, true)]
    public void WhenACommandWasSentBeforeARestart_ThenItStillCounts(int seconds, bool mustWait)
    {
        // Act: one in the future is from before the clock was set back.
        _rule.Restore(_time.GetUtcNow().AddSeconds(seconds));

        // Assert
        Assert.Equal(!mustWait, _rule.AllowsChange(Minute));
        _time.Advance(Minute);
        Assert.True(_rule.AllowsChange(Minute));
    }

    private void Add(bool isFailed = false, bool isRepeated = false) => _rule.Add(
        new LoadCallResult(LoadSetpoint.Off, _time.GetUtcNow(), WasSent: true, isFailed ? new InvalidOperationException() : null), isRepeated);

    private int GetWait(bool isGivingBack = false)
    {
        var minutes = 0;
        while (!_rule.AllowsRepetition(Minute, isGivingBack))
        {
            _time.Advance(Minute);
            minutes++;
        }

        return minutes;
    }
}
