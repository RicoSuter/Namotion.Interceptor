using HomeBlaze.Energy.Allocation.Inputs;

namespace HomeBlaze.Energy.Tests.Allocation;

public class LoadOptionsTests
{
    public static TheoryData<string> Durations => new()
    {
        nameof(LoadOptions.StartDelay),
        nameof(LoadOptions.StopDelay),
        nameof(LoadOptions.MinimumOnTime),
        nameof(LoadOptions.MinimumOffTime),
        nameof(LoadOptions.ChangeInterval)
    };

    [Theory]
    [MemberData(nameof(Durations))]
    public void WhenADurationIsNegative_ThenThrows(string duration)
    {
        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(duration, () => CreateOptions(duration, TimeSpan.FromTicks(-1)));
    }

    [Theory]
    [MemberData(nameof(Durations))]
    public void WhenADurationIsAboveOneDay_ThenThrows(string duration)
    {
        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(duration, () => CreateOptions(duration, TimeSpan.FromDays(1) + TimeSpan.FromTicks(1)));
        Assert.Throws<ArgumentOutOfRangeException>(duration, () => CreateOptions(duration, TimeSpan.MaxValue));
    }

    [Theory]
    [MemberData(nameof(Durations))]
    public void WhenADurationIsZeroOrOneDay_ThenItIsAccepted(string duration)
    {
        // Act
        var zero = CreateOptions(duration, TimeSpan.Zero);
        var oneDay = CreateOptions(duration, TimeSpan.FromDays(1));

        // Assert
        Assert.Equal(TimeSpan.Zero, GetDuration(zero, duration));
        Assert.Equal(TimeSpan.FromDays(1), GetDuration(oneDay, duration));
    }

    private static LoadOptions CreateOptions(string duration, TimeSpan value) => duration switch
    {
        nameof(LoadOptions.StartDelay) => new LoadOptions { ChangeThreshold = 690m, StartDelay = value },
        nameof(LoadOptions.StopDelay) => new LoadOptions { ChangeThreshold = 690m, StopDelay = value },
        nameof(LoadOptions.MinimumOnTime) => new LoadOptions { ChangeThreshold = 690m, MinimumOnTime = value },
        nameof(LoadOptions.MinimumOffTime) => new LoadOptions { ChangeThreshold = 690m, MinimumOffTime = value },
        nameof(LoadOptions.ChangeInterval) => new LoadOptions { ChangeThreshold = 690m, ChangeInterval = value },
        _ => throw new ArgumentException("Unknown duration.", nameof(duration))
    };

    private static TimeSpan GetDuration(LoadOptions options, string duration) => duration switch
    {
        nameof(LoadOptions.StartDelay) => options.StartDelay,
        nameof(LoadOptions.StopDelay) => options.StopDelay,
        nameof(LoadOptions.MinimumOnTime) => options.MinimumOnTime,
        nameof(LoadOptions.MinimumOffTime) => options.MinimumOffTime,
        nameof(LoadOptions.ChangeInterval) => options.ChangeInterval,
        _ => throw new ArgumentException("Unknown duration.", nameof(duration))
    };
}
