using HomeBlaze.Abstractions.Devices.Energy;

namespace HomeBlaze.Abstractions.Tests;

public class VehicleChargerControlStatusTests
{
    [Fact]
    public void WhenTheValuesAreSorted_ThenTheyGoFromTheLeastToTheMostBlocking()
    {
        // Arrange
        VehicleChargerControlStatus[] expected =
        [
            VehicleChargerControlStatus.Available,
            VehicleChargerControlStatus.SelfControlled,
            VehicleChargerControlStatus.Locked,
            VehicleChargerControlStatus.Updating,
            VehicleChargerControlStatus.Error
        ];

        // Act
        var sorted = Enum.GetValues<VehicleChargerControlStatus>().Order();

        // Assert
        Assert.Equal(expected, sorted);
    }
}
