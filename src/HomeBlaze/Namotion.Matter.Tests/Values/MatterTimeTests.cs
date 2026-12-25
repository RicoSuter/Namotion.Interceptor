using Namotion.Matter.Values;

namespace Namotion.Matter.Tests.Values;

public class MatterTimeTests
{
    [Fact]
    public void WhenConvertingToEpochSeconds_ThenTheyCountFromTheMatterEpoch()
    {
        // Act
        var start = MatterTime.ToEpochSeconds(new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var later = MatterTime.ToEpochSeconds(new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero));

        // Assert
        Assert.Equal(0, start);
        Assert.Equal(849_182_400, later);
    }

    [Fact]
    public void WhenConvertingToEpochMicroseconds_ThenTheyCountFromTheMatterEpoch()
    {
        // Act
        var microseconds = MatterTime.ToEpochMicroseconds(new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero).AddTicks(10));

        // Assert
        Assert.Equal(849_182_400_000_001, microseconds);
    }

    [Fact]
    public void WhenConvertingLocalTime_ThenWallClockIsCountedFromTheMatterEpochWithoutTimeZoneConversion()
    {
        // Act
        var seconds = MatterTime.ToLocalEpochSeconds(new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Unspecified));
        var microseconds = MatterTime.ToLocalEpochMicroseconds(new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Unspecified).AddTicks(10));

        // Assert
        Assert.Equal(849_182_400, seconds);
        Assert.Equal(849_182_400_000_001, microseconds);
    }

    [Fact]
    public void WhenReadingLocalTime_ThenKindIsUnspecified()
    {
        // Act
        var seconds = MatterTime.FromLocalEpochSeconds(849_182_400);
        var microseconds = MatterTime.FromLocalEpochMicroseconds(849_182_400_000_001);

        // Assert
        Assert.Equal(new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Unspecified), seconds);
        Assert.Equal(DateTimeKind.Unspecified, seconds.Kind);
        Assert.Equal(new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Unspecified).AddTicks(10), microseconds);
        Assert.Equal(DateTimeKind.Unspecified, microseconds.Kind);
    }

    [Theory]
    [InlineData(DateTimeKind.Utc)]
    [InlineData(DateTimeKind.Local)]
    public void WhenLocalTimeIsNotOfUnspecifiedKind_ThenConvertingThrowsArgumentException(DateTimeKind kind)
    {
        // Arrange
        var time = new DateTime(2026, 11, 28, 12, 0, 0, kind);

        // Act & Assert
        Assert.Throws<ArgumentException>(() => MatterTime.ToLocalEpochSeconds(time));
        Assert.Throws<ArgumentException>(() => MatterTime.ToLocalEpochMicroseconds(time));
    }

    [Fact]
    public void WhenTimeIsBeforeTheEpochOrAfterTheWireRange_ThenConvertingThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var beforeMatterEpoch = new DateTimeOffset(1999, 12, 31, 23, 59, 59, TimeSpan.Zero);
        var afterEpochSeconds = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(uint.MaxValue + 1L);

        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => MatterTime.ToEpochSeconds(beforeMatterEpoch));
        Assert.Throws<ArgumentOutOfRangeException>(() => MatterTime.ToEpochSeconds(afterEpochSeconds));
        Assert.Throws<ArgumentOutOfRangeException>(() => MatterTime.ToEpochMicroseconds(beforeMatterEpoch));
        Assert.Throws<ArgumentOutOfRangeException>(() => MatterTime.ToLocalEpochSeconds(new DateTime(1999, 12, 31, 23, 59, 59, DateTimeKind.Unspecified)));
        Assert.Throws<ArgumentOutOfRangeException>(() => MatterTime.ToLocalEpochMicroseconds(new DateTime(1999, 12, 31, 23, 59, 59, DateTimeKind.Unspecified)));
        Assert.Throws<ArgumentOutOfRangeException>(() => MatterTime.ToPosixMilliseconds(new DateTimeOffset(1969, 12, 31, 23, 59, 59, TimeSpan.Zero)));
    }

    [Fact]
    public void WhenTimeHasAFractionOfTheWireUnit_ThenConvertingThrowsArgumentException()
    {
        // Arrange
        var time = new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero).AddTicks(1);

        // Act & Assert
        Assert.Throws<ArgumentException>(() => MatterTime.ToEpochSeconds(time));
        Assert.Throws<ArgumentException>(() => MatterTime.ToEpochMicroseconds(time));
        Assert.Throws<ArgumentException>(() => MatterTime.ToPosixMilliseconds(time));
        Assert.Throws<ArgumentException>(() => MatterTime.ToLocalEpochSeconds(new DateTime(2026, 11, 28, 12, 0, 0, 500, DateTimeKind.Unspecified)));
    }

    [Fact]
    public void WhenConvertingDuration_ThenWholeSecondsInTheRangeOfTheFieldAreCounted()
    {
        // Act
        var seconds = MatterTime.ToSeconds(TimeSpan.FromHours(1), 0, uint.MaxValue);
        var negative = MatterTime.ToSeconds(TimeSpan.FromHours(-1), short.MinValue, short.MaxValue);
        var duration = MatterTime.FromElapsedSeconds(uint.MaxValue);

        // Assert
        Assert.Equal(3600, seconds);
        Assert.Equal(-3600, negative);
        Assert.Equal(TimeSpan.FromSeconds(uint.MaxValue), duration);
        Assert.Throws<ArgumentOutOfRangeException>(() => MatterTime.ToSeconds(TimeSpan.FromSeconds(-1), 0, uint.MaxValue));
        Assert.Throws<ArgumentOutOfRangeException>(() => MatterTime.ToSeconds(TimeSpan.FromSeconds(256), 0, byte.MaxValue));
        Assert.Throws<ArgumentException>(() => MatterTime.ToSeconds(TimeSpan.FromMilliseconds(1), 0, uint.MaxValue));
    }

    [Theory]
    [InlineData(0L, (long)byte.MaxValue)]
    [InlineData(0L, (long)ushort.MaxValue)]
    [InlineData(0L, (long)uint.MaxValue)]
    [InlineData((long)short.MinValue, (long)short.MaxValue)]
    [InlineData((long)int.MinValue, (long)int.MaxValue)]
    public void WhenDurationIsAtTheLimitsOfItsIntegerType_ThenTheLimitsAreAcceptedAndOneSecondBeyondThrows(long minSeconds, long maxSeconds)
    {
        // Act
        var maximum = MatterTime.ToSeconds(TimeSpan.FromSeconds(maxSeconds), minSeconds, maxSeconds);
        var minimum = MatterTime.ToSeconds(TimeSpan.FromSeconds(minSeconds), minSeconds, maxSeconds);

        // Assert
        Assert.Equal((maxSeconds, minSeconds), (maximum, minimum));
        Assert.Throws<ArgumentOutOfRangeException>(() => MatterTime.ToSeconds(TimeSpan.FromSeconds(maxSeconds + 1), minSeconds, maxSeconds));
        Assert.Throws<ArgumentOutOfRangeException>(() => MatterTime.ToSeconds(TimeSpan.FromSeconds(minSeconds - 1), minSeconds, maxSeconds));
    }

    [Fact]
    public void WhenDurationIsExtremeOrHasANegativeFraction_ThenConvertingThrows()
    {
        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => MatterTime.ToSeconds(TimeSpan.MaxValue, 0, uint.MaxValue));
        Assert.Throws<ArgumentOutOfRangeException>(() => MatterTime.ToSeconds(TimeSpan.MinValue, int.MinValue, int.MaxValue));
        Assert.Throws<ArgumentOutOfRangeException>(() => MatterTime.ToSeconds(Timeout.InfiniteTimeSpan, 0, uint.MaxValue));
        Assert.Throws<ArgumentException>(() => MatterTime.ToSeconds(TimeSpan.FromMilliseconds(-1500), int.MinValue, int.MaxValue));
    }

    [Fact]
    public void WhenTimeIsTheLastSecondOfEpochSeconds_ThenItIsAcceptedAndTheNextThrows()
    {
        // Arrange
        var last = new DateTimeOffset(2136, 2, 7, 6, 28, 15, TimeSpan.Zero);

        // Act
        var seconds = MatterTime.ToEpochSeconds(last);

        // Assert
        Assert.Equal(uint.MaxValue, seconds);
        Assert.Throws<ArgumentOutOfRangeException>(() => MatterTime.ToEpochSeconds(last.AddTicks(1)));
    }

    [Fact]
    public void WhenLocalTimeIsOutsideDateTime_ThenReadingThrowsFormatException()
    {
        // Act & Assert
        Assert.Throws<FormatException>(() => MatterTime.FromLocalEpochSeconds(long.MaxValue));
        Assert.Throws<FormatException>(() => MatterTime.FromLocalEpochMicroseconds(long.MinValue));
    }
}
