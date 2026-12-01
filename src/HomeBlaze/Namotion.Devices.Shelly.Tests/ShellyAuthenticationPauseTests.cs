using System.Net;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.Shelly.Authentication;
using Xunit;

namespace Namotion.Devices.Shelly.Tests;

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
        Assert.Null(_pause.TryEnter(isCommand: true, out _));

        // Act
        Reject();
        _timeProvider.Advance(TimeSpan.FromSeconds(29));

        // Assert
        Assert.Equal("rejected", _pause.TryEnter(isCommand: true, out _)?.Message);
    }

    [Fact]
    public void WhenAPauseForARejectionEnds_ThenOnlyOneRequestIsSent()
    {
        // Arrange
        Reject();
        _timeProvider.Advance(TimeSpan.FromSeconds(30));

        // Act
        var first = _pause.TryEnter(isCommand: false, out var isFirstProbe);
        var second = _pause.TryEnter(isCommand: true, out var isSecondProbe);

        // Assert
        Assert.Null(first);
        Assert.True(isFirstProbe);
        Assert.NotNull(second);
        Assert.False(isSecondProbe);
        Assert.Throws<ShellyAuthenticationException>(_pause.ThrowIfRejected);
    }

    [Fact]
    public void WhenAProbeHasNoOutcome_ThenAnotherOneIsSentLater()
    {
        // Arrange
        Reject();
        _timeProvider.Advance(TimeSpan.FromSeconds(30));
        _pause.TryEnter(isCommand: false, out _);

        // Act
        _timeProvider.Advance(TimeSpan.FromSeconds(30));
        var refusal = _pause.TryEnter(isCommand: false, out var isProbe);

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
        Assert.True(_pause.IsRejected);
        Assert.NotNull(_pause.TryEnter(isCommand: true, out _));
    }

    [Fact]
    public void WhenAProbeSucceeds_ThenThePauseEndsAndTheNextOneIsShortAgain()
    {
        // Arrange
        Reject();
        _timeProvider.Advance(TimeSpan.FromSeconds(30));
        _pause.TryEnter(isCommand: false, out var isProbe);

        // Act
        _pause.ReportAccepted(isProbe);
        var refusal = _pause.TryEnter(isCommand: true, out _);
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
        _pause.TryEnter(isCommand: false, out var isProbe);

        // Act
        Throttle(isProbe);

        // Assert
        Assert.True(_pause.IsRejected);
        Assert.Equal("rejected", _pause.TryEnter(isCommand: true, out _)?.Message);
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
