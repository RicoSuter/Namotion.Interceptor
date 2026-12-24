using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Blazor.Texts;
using HomeBlaze.Energy.Loads.Vehicles;

namespace HomeBlaze.Energy.Blazor.Tests.Texts;

public class CarLevelTextTests
{
    private static readonly DateTimeOffset Now = TestResults.Now;

    public static TheoryData<VehicleLevelUnknownReason> Reasons => [.. Enum.GetValues<VehicleLevelUnknownReason>()];

    [Theory]
    [InlineData(5, 0, "46%", "Level now: 46%")]
    [InlineData(5, 400, "about 46%", "Level now: about 46% (0.4 kWh charged since)")]
    [InlineData(25, 0, "46%, read 25 min ago", "Level now: 46% (read 25 min ago)")]
    [InlineData(179, 3120, "about 46%, read 2 h ago", "Level now: about 46% (read 2 h ago, 3.1 kWh charged since)")]
    [InlineData(3000, 0, "46%, read 2 days ago", "Level now: 46% (read 2 days ago)")]
    [InlineData(-30, 0, "46%", "Level now: 46%")] // the clock of the car is ahead
    public void WhenTheLevelIsKnown_ThenItIsOnlyAboutWhenItIsCalculatedAndOldWhenItIs(int minutes, int chargedEnergy, string expected, string expectedFully)
    {
        // Arrange
        var status = new VehicleStatus("Car", 0.4567m, UnknownReason: null, Now.AddMinutes(-minutes), chargedEnergy);

        // Act & Assert
        Assert.Equal((expected, expectedFully), (CarLevelText.Describe(status, Now), CarLevelText.DescribeFully(status, Now)));
        Assert.Null(CarLevelText.DescribeUnknown(status));
    }

    [Theory]
    [MemberData(nameof(Reasons))]
    public void WhenTheLevelIsNotKnown_ThenTheTextSaysWhy(VehicleLevelUnknownReason reason)
    {
        // Arrange
        var status = new VehicleStatus("Car", Level: null, reason, Now.AddHours(-5), ChargedEnergy: 0m);

        // Act
        var why = CarLevelText.DescribeUnknown(status);

        // Assert
        Assert.EndsWith(".", why, StringComparison.Ordinal);
        Assert.Equal(("level not known", $"Level now: not known. {why}"), (CarLevelText.Describe(status, Now), CarLevelText.DescribeFully(status, Now)));
    }

    [Fact]
    public void WhenOnlyTheLastReadingIsKnown_ThenAnOldOneIsNotTheLevelOfNow()
    {
        // Act & Assert
        Assert.Equal("This car has not reported its level yet", CarLevelText.DescribeReading(null, Now));
        Assert.Equal("Level now: 46%", CarLevelText.DescribeReading((0.456m, Now.AddMinutes(-9)), Now));
        Assert.Equal("Last level: 46%, read 1 day ago", CarLevelText.DescribeReading((0.456m, Now.AddHours(-47)), Now));
    }
}
