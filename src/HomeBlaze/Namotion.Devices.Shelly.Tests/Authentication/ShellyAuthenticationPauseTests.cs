using System.Net;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.Shelly.Authentication;
using Xunit;

namespace Namotion.Devices.Shelly.Tests.Authentication;

public class ShellyAuthenticationPauseTests
{
    private readonly FakeTimeProvider _timeProvider = new();
    private readonly ShellyAuthenticationPause _pause;

    public ShellyAuthenticationPauseTests()
    {
        _pause = new ShellyAuthenticationPause(_timeProvider);
    }

    private void Reject(bool isProbe = false) => _pause.Start("rejected", isProbe);

    private void Throttle(bool isProbe = false) => _pause.Start("throttled", isProbe, HttpStatusCode.TooManyRequests);

    [Fact]
    public void WhenPasswordIsRejectedDuringThrottling_ThenCommandsAreBlockedForAFullPause()
    {
        // Arrange
        Throttle();
        _timeProvider.Advance(TimeSpan.FromSeconds(4));
        Assert.Null(_pause.TryEnter(ShellyRequestKind.Stop, out _));

        // Act
        Reject();
        var remaining = _pause.Remaining;
        _timeProvider.Advance(TimeSpan.FromSeconds(29));

        // Assert: the throttling before does not make the first pause for a rejection longer.
        Assert.Equal(TimeSpan.FromSeconds(30), remaining);
        Assert.Equal("rejected", _pause.TryEnter(ShellyRequestKind.Stop, out _)?.Message);
    }

    [Fact]
    public void WhenAPauseForARejectionEnds_ThenOnlyOneRequestIsSent()
    {
        // Arrange
        Reject();
        _timeProvider.Advance(TimeSpan.FromSeconds(30));

        // Act
        var first = _pause.TryEnter(ShellyRequestKind.Poll, out var isFirstProbe);
        var second = _pause.TryEnter(ShellyRequestKind.Stop, out var isSecondProbe);

        // Assert
        Assert.Null(first);
        Assert.True(isFirstProbe);
        Assert.NotNull(second);
        Assert.False(isSecondProbe);
        Assert.NotNull(_pause.Rejection);
    }

    [Fact]
    public void WhenAPauseForARejectionEnds_ThenACommandThatCouldStartAMovementIsNotTheProbe()
    {
        // Arrange
        Reject();
        _timeProvider.Advance(TimeSpan.FromSeconds(30));

        // Act
        var command = _pause.TryEnter(ShellyRequestKind.Command, out var isCommandProbe);
        var stop = _pause.TryEnter(ShellyRequestKind.Stop, out var isStopProbe);

        // Assert
        Assert.NotNull(command);
        Assert.False(isCommandProbe);
        Assert.Null(stop);
        Assert.True(isStopProbe);
    }

    [Fact]
    public void WhenTheSamePasswordIsSavedAgain_ThenItIsTriedAtOnceAndTheNextPauseIsLong()
    {
        // Arrange
        Reject();

        // Act
        _pause.RetryNow();
        var refusal = _pause.TryEnter(ShellyRequestKind.Stop, out var isProbe);
        Reject(isProbe);

        // Assert
        Assert.Null(refusal);
        Assert.Equal(TimeSpan.FromMinutes(5), _pause.Remaining);
    }

    [Fact]
    public void WhenAnotherPasswordIsRejected_ThenItsFirstPauseIsLong()
    {
        // Arrange
        Reject();
        var next = new ShellyAuthenticationPause(_timeProvider);

        // Act
        next.ContinueFrom(_pause);
        var refusal = next.TryEnter(ShellyRequestKind.Poll, out var isProbe);
        next.Start("rejected", isProbe);

        // Assert
        Assert.Null(refusal);
        Assert.Equal(TimeSpan.FromMinutes(5), next.Remaining);
    }

    [Fact]
    public void WhenAPauseIsEndedEarly_ThenACommandThatCouldStartAMovementIsNotTheProbe()
    {
        // Arrange
        Reject();

        // Act
        _pause.RetryNow();
        var command = _pause.TryEnter(ShellyRequestKind.Command, out _);
        var stop = _pause.TryEnter(ShellyRequestKind.Stop, out var isStopProbe);

        // Assert
        Assert.NotNull(command);
        Assert.Null(stop);
        Assert.True(isStopProbe);
    }

    [Fact]
    public void WhenAProbeHasNoOutcome_ThenAnotherOneIsSentLater()
    {
        // Arrange
        Reject();
        _timeProvider.Advance(TimeSpan.FromSeconds(30));
        _pause.TryEnter(ShellyRequestKind.Poll, out _);

        // Act
        _timeProvider.Advance(TimeSpan.FromSeconds(30));
        var refusal = _pause.TryEnter(ShellyRequestKind.Poll, out var isProbe);

        // Assert
        Assert.Null(refusal);
        Assert.True(isProbe);
    }

    [Fact]
    public void WhenAnEarlierRequestSucceedsAfterARejection_ThenThePauseStays()
    {
        // Arrange
        Reject();

        // Act
        _pause.ReportAccepted(isProbe: false);

        // Assert
        Assert.NotNull(_pause.Rejection);
        Assert.NotNull(_pause.TryEnter(ShellyRequestKind.Stop, out _));
    }

    [Fact]
    public void WhenAProbeSucceeds_ThenThePauseEndsAndTheNextOneIsShortAgain()
    {
        // Arrange
        Reject();
        _timeProvider.Advance(TimeSpan.FromSeconds(30));
        _pause.TryEnter(ShellyRequestKind.Poll, out var isProbe);

        // Act
        _pause.ReportAccepted(isProbe);
        var refusal = _pause.TryEnter(ShellyRequestKind.Stop, out _);
        Reject();

        // Assert
        Assert.Null(refusal);
        Assert.Equal(TimeSpan.FromSeconds(30), _pause.Remaining);
    }

    [Fact]
    public void WhenAProbeIsThrottled_ThenThePasswordStaysRejected()
    {
        // Arrange
        Reject();
        _timeProvider.Advance(TimeSpan.FromSeconds(30));
        _pause.TryEnter(ShellyRequestKind.Poll, out var isProbe);

        // Act
        Throttle(isProbe);

        // Assert
        Assert.NotNull(_pause.Rejection);
        Assert.Equal("rejected", _pause.TryEnter(ShellyRequestKind.Stop, out _)?.Message);
    }

    [Fact]
    public void WhenDeviceKeepsThrottling_ThenThePauseDoublesUpTo5Minutes()
    {
        // Act
        var durations = new List<double>();
        for (var i = 0; i < 8; i++)
        {
            Throttle();
            durations.Add(_pause.Remaining.TotalSeconds);
            _timeProvider.Advance(_pause.Remaining);
        }

        // Assert
        Assert.Equal([5, 10, 20, 40, 80, 160, 300, 300], durations);
    }
}
