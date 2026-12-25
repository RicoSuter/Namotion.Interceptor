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
        var unspecified = MatterTime.ToLocalEpochSeconds(new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Unspecified));
        var local = MatterTime.ToLocalEpochSeconds(new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Local));
        var microseconds = MatterTime.ToLocalEpochMicroseconds(new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Unspecified).AddTicks(10));

        // Assert
        Assert.Equal(849_182_400, unspecified);
        Assert.Equal(849_182_400, local);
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

    [Fact]
    public void WhenLocalTimeIsUtc_ThenConvertingThrowsArgumentException()
    {
        // Arrange
        var utc = new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);

        // Act & Assert
        Assert.Throws<ArgumentException>(() => MatterTime.ToLocalEpochSeconds(utc));
        Assert.Throws<ArgumentException>(() => MatterTime.ToLocalEpochMicroseconds(utc));
    }

    [Fact]
    public void WhenLocalTimeIsOutsideDateTime_ThenReadingThrowsFormatException()
    {
        // Act & Assert
        Assert.Throws<FormatException>(() => MatterTime.FromLocalEpochSeconds(long.MaxValue));
        Assert.Throws<FormatException>(() => MatterTime.FromLocalEpochMicroseconds(long.MinValue));
    }
}
