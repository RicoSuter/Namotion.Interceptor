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
}
