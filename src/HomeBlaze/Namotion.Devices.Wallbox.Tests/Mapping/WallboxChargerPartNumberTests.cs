using Namotion.Devices.Wallbox.Model;
using Namotion.Devices.Wallbox.Tests.Testing;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests.Mapping;

public class WallboxChargerPartNumberTests
{
    [Theory]
    [InlineData("PLP1-0-2-4-9-002", "Pulsar MAX")]
    [InlineData("PLM2-1-2-4-9-001", "Pulsar MAX")]
    [InlineData("PLS1-0-2-4-F-002", "Pulsar Plus")]
    [InlineData("CPB1-0-2-4-9-001", "Commander 2")]
    [InlineData("CPC1-0-2-4-9-001", "Commander 2")]
    [InlineData("QSA1-0-2-4-9-001", "Quasar")]
    [InlineData("QSB1-0-2-4-9-001", "Quasar 2")]
    [InlineData("SPB1-0-2-4-9-001", "Supernova")]
    [InlineData("CMX1-0-2-4-9-001", "Copper SB")]
    public void WhenKnownPartNumber_ThenMapsToModelName(string partNumber, string expectedModel)
    {
        // Arrange
        var status = new ChargerStatusResponse
        {
            ConfigData = new ChargerConfiguration { PartNumber = partNumber }
        };

        // Act
        var values = WallboxStatusMapper.Map(status);

        // Assert
        Assert.Equal(expectedModel, values.Model);
        Assert.Equal(partNumber, values.ProductCode);
    }

    [Fact]
    public void WhenUnknownPartNumber_ThenReturnsPartNumberAsModel()
    {
        // Arrange
        var status = new ChargerStatusResponse
        {
            ConfigData = new ChargerConfiguration { PartNumber = "XYZ1-0-0-0-0-001" }
        };

        // Act
        var values = WallboxStatusMapper.Map(status);

        // Assert
        Assert.Equal("XYZ1-0-0-0-0-001", values.Model);
    }

    [Fact]
    public async Task WhenPartNumberIsShorterThanAModelPrefix_ThenTheStatusIsAppliedAndTheModelIsThePartNumber()
    {
        // Arrange
        var (charger, _) = TestCharger.Create(() => Task.FromResult("""{"status_id":194,"config_data":{"part_number":"PL"}}"""));

        // Act
        await charger.PollAsync(CancellationToken.None);

        // Assert
        Assert.Equal(("PL", "PL"), (charger.Model, charger.ProductCode));
        Assert.NotNull(charger.LastUpdated);
    }

    [Fact]
    public void WhenPartNumberNull_ThenModelNull()
    {
        // Arrange
        var status = new ChargerStatusResponse
        {
            ConfigData = new ChargerConfiguration { PartNumber = null }
        };

        // Act
        var values = WallboxStatusMapper.Map(status);

        // Assert
        Assert.Null(values.Model);
        Assert.Null(values.ProductCode);
    }

    [Fact]
    public void WhenNoConfigData_ThenModelNull()
    {
        // Arrange
        var status = new ChargerStatusResponse();

        // Act
        var values = WallboxStatusMapper.Map(status);

        // Assert
        Assert.Null(values.Model);
    }
}
