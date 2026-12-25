using HomeBlaze.Components.Abstractions.Expressions;

namespace HomeBlaze.Services.Tests;

public class AutomationDurationTests
{
    [Theory]
    [InlineData("20s", 0, 0, 20)]
    [InlineData(" 1h30m ", 1, 30, 0)]
    [InlineData("8h30m", 8, 30, 0)]
    [InlineData("1.5d", 36, 0, 0)]
    [InlineData("-5m", 0, -5, 0)]
    public void WhenADurationLiteralIsParsed_ThenItIsTheDuration(string text, int hours, int minutes, int seconds)
    {
        // Act
        var isParsed = AutomationDuration.TryParse(text, out var duration);

        // Assert
        Assert.True(isParsed);
        Assert.Equal(new TimeSpan(hours, minutes, seconds), duration);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("20")]
    [InlineData("abc")]
    [InlineData("now")]
    [InlineData("20s > 1s")]
    [InlineData("20 s")]
    [InlineData("36501d")]
    [InlineData("-36500d - 1ms")]
    public void WhenTheTextIsNoDuration_ThenItIsNotParsed(string? text)
    {
        // Act
        var isParsed = AutomationDuration.TryParse(text, out _);

        // Assert
        Assert.False(isParsed);
    }

    [Theory]
    [InlineData("36501d")]
    [InlineData("-36501d")]
    public void WhenTheDurationIsLongerThanTheMaximum_ThenItIsNotParsedAndIsZero(string text)
    {
        // Act
        var isParsed = AutomationDuration.TryParse(text, out var duration);

        // Assert
        Assert.False(isParsed);
        Assert.Equal(TimeSpan.Zero, duration);
    }

    [Fact]
    public void WhenTheDurationIsTheMaximum_ThenItIsParsed()
    {
        // Act
        var isParsed = AutomationDuration.TryParse("36500d", out var duration);

        // Assert
        Assert.True(isParsed);
        Assert.Equal(AutomationDuration.Maximum, duration);
    }

    public static TheoryData<TimeSpan> RoundTripDurations => new()
    {
        new TimeSpan(2, 3, 4, 5, 6),
        TimeSpan.FromTicks(5000),
        -TimeSpan.FromTicks(12345),
        AutomationDuration.Maximum - TimeSpan.FromTicks(1)
    };

    [Theory]
    [MemberData(nameof(RoundTripDurations))]
    public void WhenAFormattedDurationIsParsed_ThenItIsTheSameDuration(TimeSpan duration)
    {
        // Act
        var isParsed = AutomationDuration.TryParse(DurationFormat.Format(duration), out var parsed);

        // Assert
        Assert.True(isParsed);
        Assert.Equal(duration, parsed);
    }
}
