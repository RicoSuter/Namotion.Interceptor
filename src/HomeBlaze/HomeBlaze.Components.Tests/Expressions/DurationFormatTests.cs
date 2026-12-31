using HomeBlaze.Components.Abstractions.Expressions;
using Xunit;

namespace HomeBlaze.Components.Tests.Expressions;

public class DurationFormatTests
{
    public static TheoryData<TimeSpan, string> FormattedDurations => new()
    {
        { TimeSpan.FromSeconds(20), "20s" },
        { TimeSpan.FromMinutes(90), "1h30m" },
        { TimeSpan.FromHours(36), "1d12h" },
        { TimeSpan.FromMilliseconds(500), "500ms" },
        { TimeSpan.Zero, "0s" },
        { TimeSpan.FromMinutes(-5), "-5m" },
        { new TimeSpan(1, 2, 3, 4, 5), "1d2h3m4s5ms" },
        { TimeSpan.FromTicks(5000), "0.5ms" },
        { TimeSpan.FromTicks(15000), "1.5ms" },
        { TimeSpan.FromDays(1) + TimeSpan.FromTicks(1), "1d0.0001ms" },
        { -TimeSpan.FromTicks(12345), "-1.2345ms" },
        { TimeSpan.MinValue, "-10675199d2h48m5s477.5808ms" }
    };

    [Theory]
    [MemberData(nameof(FormattedDurations))]
    public void WhenADurationIsFormatted_ThenItIsWrittenWithItsUnits(TimeSpan duration, string expected)
    {
        // Act
        var text = DurationFormat.Format(duration);

        // Assert
        Assert.Equal(expected, text);
    }
}
