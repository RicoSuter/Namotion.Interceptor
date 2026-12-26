using HomeBlaze.Abstractions.Devices.Climate;
using HomeBlaze.Abstractions.Sensors;
using Namotion.Devices.Matter.Devices;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter.Tests.Devices;

public class MatterConversionsTests
{
    [Fact]
    public void WhenOccupancyHasBitZero_ThenPresenceIsDetected()
    {
        // Act
        var occupied = MatterConversions.ToIsPresent(OccupancySensing.OccupancyBitmap.Occupied);
        var unoccupied = MatterConversions.ToIsPresent(0);

        // Assert
        Assert.True(occupied);
        Assert.False(unoccupied);
    }

    [Fact]
    public void WhenContactStateIsConverted_ThenTrueIsClosed()
    {
        // Act
        var inContact = MatterConversions.ToDoorState(true);
        var notInContact = MatterConversions.ToDoorState(false);

        // Assert
        Assert.Equal(DoorState.Closed, inContact);
        Assert.Equal(DoorState.Open, notInContact);
    }

    [Theory]
    [InlineData(Thermostat.SystemModeEnum.Off, ThermostatMode.Off)]
    [InlineData(Thermostat.SystemModeEnum.Heat, ThermostatMode.Heat)]
    [InlineData(Thermostat.SystemModeEnum.EmergencyHeat, ThermostatMode.Heat)]
    [InlineData(Thermostat.SystemModeEnum.Cool, ThermostatMode.Cool)]
    [InlineData(Thermostat.SystemModeEnum.Precooling, ThermostatMode.Cool)]
    [InlineData(Thermostat.SystemModeEnum.Auto, ThermostatMode.HeatCool)]
    [InlineData(Thermostat.SystemModeEnum.FanOnly, ThermostatMode.Other)]
    [InlineData(Thermostat.SystemModeEnum.Dry, ThermostatMode.Other)]
    [InlineData(Thermostat.SystemModeEnum.Sleep, ThermostatMode.Other)]
    [InlineData((Thermostat.SystemModeEnum)2, ThermostatMode.Other)]
    public void WhenSystemModeIsConverted_ThenEachModeHasItsThermostatMode(Thermostat.SystemModeEnum systemMode, ThermostatMode expected)
    {
        // Act
        var mode = MatterConversions.ToThermostatMode(systemMode);

        // Assert
        Assert.Equal(expected, mode);
    }

    [Theory]
    [InlineData(0u, ThermostatRunningState.Idle)]
    [InlineData((uint)Thermostat.RelayStateBitmap.Heat, ThermostatRunningState.Heating)]
    [InlineData((uint)Thermostat.RelayStateBitmap.HeatStage2, ThermostatRunningState.Heating)]
    [InlineData((uint)(Thermostat.RelayStateBitmap.Heat | Thermostat.RelayStateBitmap.Cool | Thermostat.RelayStateBitmap.Fan), ThermostatRunningState.Heating)]
    [InlineData((uint)Thermostat.RelayStateBitmap.Cool, ThermostatRunningState.Cooling)]
    [InlineData((uint)(Thermostat.RelayStateBitmap.CoolStage2 | Thermostat.RelayStateBitmap.Fan), ThermostatRunningState.Cooling)]
    [InlineData((uint)Thermostat.RelayStateBitmap.Fan, ThermostatRunningState.Fan)]
    [InlineData((uint)Thermostat.RelayStateBitmap.FanStage2, ThermostatRunningState.Fan)]
    [InlineData((uint)Thermostat.RelayStateBitmap.FanStage3, ThermostatRunningState.Fan)]
    public void WhenRelayStateIsConverted_ThenHeatingWinsOverCoolingAndCoolingOverFan(uint relayState, ThermostatRunningState expected)
    {
        // Act
        var runningState = MatterConversions.ToThermostatRunningState((Thermostat.RelayStateBitmap)relayState);

        // Assert
        Assert.Equal(expected, runningState);
    }

    [Theory]
    [InlineData(1.0, null, null, 254)]
    [InlineData(0.001, 10, 200, 10)]
    [InlineData(1.0, 10, 200, 200)]
    [InlineData(0.001, 0, null, 1)]
    [InlineData(0.5, 200, 100, 100)]
    [InlineData(0.5, null, 0, 1)]
    public void WhenBrightnessIsConverted_ThenLevelIsClampedToTheRange(double brightness, int? minLevel, int? maxLevel, int expected)
    {
        // Act
        var level = MatterConversions.ToLevel((decimal)brightness, (byte?)minLevel, (byte?)maxLevel);

        // Assert
        Assert.Equal((byte)expected, level);
    }

    [Theory]
    [InlineData((ushort)153, 0.0)]
    [InlineData((ushort)500, 1.0)]
    public void WhenColorTemperatureIsConverted_ThenWarmIsZeroAndCoolIsOne(ushort mireds, double expected)
    {
        // Act
        var colorTemperature = MatterConversions.ToColorTemperature((ushort)(653 - mireds), 153, 500);

        // Assert
        Assert.Equal((decimal)expected, colorTemperature);
    }

    [Fact]
    public void WhenColorTemperatureRangeIsUnknown_ThenColorTemperatureIsNull()
    {
        // Act
        var colorTemperature = MatterConversions.ToColorTemperature(300, null, 500);

        // Assert
        Assert.Null(colorTemperature);
    }

    [Fact]
    public void WhenColorTemperatureIsSet_ThenMiredsAreWithinThePhysicalRange()
    {
        // Act
        var warmest = MatterConversions.ToMireds(0m, 153, 500);
        var coolest = MatterConversions.ToMireds(1m, 153, 500);

        // Assert
        Assert.Equal((ushort)500, warmest);
        Assert.Equal((ushort)153, coolest);
    }

    [Theory]
    [InlineData(0, 1, "#FF0000")]
    [InlineData(120, 1, "#00FF00")]
    [InlineData(240, 0.5, "#8080FF")]
    public void WhenHueAndSaturationAreConverted_ThenColorHasFullValue(double hue, double saturation, string expected)
    {
        // Act
        var color = MatterConversions.FromHueSaturation(hue, saturation);

        // Assert
        Assert.Equal(expected, color);
    }

    [Fact]
    public void WhenRedIsConvertedToXyAndBack_ThenColorIsRed()
    {
        // Act
        var (x, y) = MatterConversions.ToXy("#FF0000");

        // Assert
        Assert.Equal("#FF0000", MatterConversions.FromXy(x, y));
    }

    [Fact]
    public void WhenColorIsNotHex_ThenFormatExceptionIsThrown()
    {
        // Act & Assert
        Assert.Throws<FormatException>(() => MatterConversions.ToXy("red"));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(127, 180)]
    [InlineData(254, 360)]
    public void WhenHueIsConverted_ThenLevelsMapToDegreesAndBack(byte hue, double degrees)
    {
        // Act
        var fromHue = MatterConversions.FromHue(hue);
        var toHue = MatterConversions.ToHue(degrees);

        // Assert
        Assert.Equal(degrees, fromHue, 0.5);
        Assert.Equal(hue, toHue);
    }

    [Fact]
    public void WhenSaturationIsConverted_ThenFullSaturationIsTheMaximumLevel()
    {
        // Act
        var fromSaturation = MatterConversions.FromSaturation(254);
        var toSaturation = MatterConversions.ToSaturation(1.0);

        // Assert
        Assert.Equal(1.0, fromSaturation);
        Assert.Equal(254, toSaturation);
    }

    [Fact]
    public void WhenHueOrSaturationIsHalfwayBetweenLevels_ThenItIsRoundedAwayFromZero()
    {
        // Act: 270 degrees and 0.75 are both 190.5 levels
        var hue = MatterConversions.ToHue(270);
        var saturation = MatterConversions.ToSaturation(0.75);

        // Assert
        Assert.Equal(191, hue);
        Assert.Equal(191, saturation);
    }

    [Fact]
    public void WhenEndDeviceReportsItsParent_ThenSignalStrengthIsTheParentsAverageRssi()
    {
        // Arrange
        var neighbors = new[] { CreateNeighbor(averageRssi: -70, lastRssi: null) };

        // Act
        var signalStrength = MatterConversions.ToSignalStrength(neighbors);

        // Assert
        Assert.Equal(-70, signalStrength);
    }

    [Fact]
    public void WhenRouterReportsRoutersAndChildren_ThenSignalStrengthIsTheStrongestRouter()
    {
        // Arrange
        var neighbors = new[]
        {
            CreateNeighbor(averageRssi: -80, lastRssi: -81),
            CreateNeighbor(averageRssi: -40, lastRssi: -41, isChild: true),
            CreateNeighbor(averageRssi: -65, lastRssi: -66),
            CreateNeighbor(averageRssi: -72, lastRssi: -70)
        };

        // Act
        var signalStrength = MatterConversions.ToSignalStrength(neighbors);

        // Assert
        Assert.Equal(-65, signalStrength);
    }

    [Fact]
    public void WhenAverageRssiIsNotReported_ThenLastRssiIsUsed()
    {
        // Arrange
        var neighbors = new[] { CreateNeighbor(averageRssi: null, lastRssi: -71) };

        // Act
        var signalStrength = MatterConversions.ToSignalStrength(neighbors);

        // Assert
        Assert.Equal(-71, signalStrength);
    }

    [Theory]
    [InlineData(127, 127, null)]
    [InlineData(127, -71, -71)]
    [InlineData(-71, 127, -71)]
    [InlineData(null, 127, null)]
    public void WhenRssiIsTheInvalidMarker_ThenItCountsAsNotReported(int? averageRssi, int? lastRssi, int? expected)
    {
        // Arrange
        var neighbors = new[] { CreateNeighbor((sbyte?)averageRssi, (sbyte?)lastRssi) };

        // Act
        var signalStrength = MatterConversions.ToSignalStrength(neighbors);

        // Assert
        Assert.Equal(expected, signalStrength);
    }

    [Fact]
    public void WhenNeighborTableListsOnlyChildren_ThenSignalStrengthIsNull()
    {
        // Arrange
        var neighbors = new[]
        {
            CreateNeighbor(averageRssi: -55, lastRssi: -56, isChild: true),
            CreateNeighbor(averageRssi: -68, lastRssi: -67, isChild: true)
        };

        // Act
        var signalStrength = MatterConversions.ToSignalStrength(neighbors);

        // Assert
        Assert.Null(signalStrength);
    }

    [Fact]
    public void WhenNeighborTableIsEmpty_ThenSignalStrengthIsNull()
    {
        // Act
        var signalStrength = MatterConversions.ToSignalStrength([]);

        // Assert
        Assert.Null(signalStrength);
    }

    private static ThreadNetworkDiagnostics.NeighborTableStruct CreateNeighbor(sbyte? averageRssi, sbyte? lastRssi, bool isChild = false) => new()
    {
        ExtAddress = 0x0102030405060708,
        Age = TimeSpan.FromSeconds(10),
        Rloc16 = 0x1000,
        LinkFrameCounter = 1,
        MleFrameCounter = 1,
        Lqi = 3,
        AverageRssi = averageRssi,
        LastRssi = lastRssi,
        FrameErrorRate = 0,
        MessageErrorRate = 0,
        RxOnWhenIdle = true,
        FullThreadDevice = true,
        FullNetworkData = true,
        IsChild = isChild
    };
}
