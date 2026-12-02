using Namotion.Devices.ZWave.Mapping;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave.Tests.Mapping;

public class ZWaveSensorMappingTests
{
    [Theory]
    [InlineData(SensorMultilevelSensorType.Temperature, 0, false, (int)ZWaveSensorTarget.Temperature)]
    [InlineData(SensorMultilevelSensorType.Temperature, 1, false, (int)ZWaveSensorTarget.Temperature)]
    [InlineData(SensorMultilevelSensorType.RelativeHumidity, 0, false, (int)ZWaveSensorTarget.Humidity)]
    [InlineData(SensorMultilevelSensorType.RelativeHumidity, 1, false, (int)ZWaveSensorTarget.Generic)]
    [InlineData(SensorMultilevelSensorType.Luminance, 1, false, (int)ZWaveSensorTarget.Illuminance)]
    [InlineData(SensorMultilevelSensorType.Luminance, 0, false, (int)ZWaveSensorTarget.Generic)]
    [InlineData(SensorMultilevelSensorType.RainRate, 1, false, (int)ZWaveSensorTarget.RainRate)]
    [InlineData(SensorMultilevelSensorType.GeneralPurposeValue, 1, true, (int)ZWaveSensorTarget.TotalRain)]
    [InlineData(SensorMultilevelSensorType.GeneralPurposeValue, 1, false, (int)ZWaveSensorTarget.Generic)]
    [InlineData(SensorMultilevelSensorType.Co2Level, 0, false, (int)ZWaveSensorTarget.CarbonDioxide)]
    [InlineData(SensorMultilevelSensorType.WaterTemperature, 0, false, (int)ZWaveSensorTarget.Generic)]
    [InlineData(SensorMultilevelSensorType.Voltage, 0, false, (int)ZWaveSensorTarget.Generic)]
    public void WhenAMultilevelSensorTypeAndScaleAreClassified_ThenOnlyTheContractScalesMap(SensorMultilevelSensorType sensorType, byte scale, bool hasRainRate, int expected)
    {
        // Act
        var target = ZWaveSensorMapping.ClassifyMultilevel(sensorType, scale, hasRainRate);

        // Assert
        Assert.Equal((ZWaveSensorTarget)expected, target);
    }

    [Theory]
    [InlineData((int)ZWaveSensorTarget.Temperature, 1, 70.7, 21.5)]
    [InlineData((int)ZWaveSensorTarget.Temperature, 0, 21.5, 21.5)]
    [InlineData((int)ZWaveSensorTarget.Humidity, 0, 45, 0.45)]
    [InlineData((int)ZWaveSensorTarget.RainRate, 1, 2, 50.8)]
    [InlineData((int)ZWaveSensorTarget.Generic, 1, 3.3, 3.3)]
    public void WhenAMultilevelReadingIsConverted_ThenItHasTheUnitOfItsContract(int target, byte scale, decimal value, decimal expected)
    {
        // Act
        var converted = ZWaveSensorMapping.ConvertMultilevel((ZWaveSensorTarget)target, scale, value);

        // Assert
        Assert.Equal(expected, converted);
    }

    [Fact]
    public void WhenAMultilevelSensorTypeIsNamed_ThenItIsTheGeneratedMemberOrItsNumber()
    {
        // Act & Assert
        Assert.Equal("Voltage", ZWaveSensorMapping.GetMultilevelName(SensorMultilevelSensorType.Voltage));
        Assert.Equal("Type250", ZWaveSensorMapping.GetMultilevelName((SensorMultilevelSensorType)250));
        Assert.Equal("Voltage", ZWaveSensorMapping.GetMultilevelLabel(SensorMultilevelSensorType.Voltage));
    }

    [Theory]
    [InlineData(MeterType.ElectricMeter, 0, (int)ZWaveMeterTarget.Energy)]
    [InlineData(MeterType.ElectricMeter, 2, (int)ZWaveMeterTarget.Power)]
    [InlineData(MeterType.ElectricMeter, 4, (int)ZWaveMeterTarget.Generic)]
    [InlineData(MeterType.GasMeter, 0, (int)ZWaveMeterTarget.Generic)]
    [InlineData(MeterType.HeatingMeter, 0, (int)ZWaveMeterTarget.Generic)]
    public void WhenAMeterScaleIsClassified_ThenOnlyElectricKilowattHoursAndWattsMap(MeterType meterType, int scale, int expected)
    {
        // Act
        var target = ZWaveSensorMapping.ClassifyMeter(meterType, scale);

        // Assert
        Assert.Equal((ZWaveMeterTarget)expected, target);
    }

    [Theory]
    [InlineData(MeterType.ElectricMeter, 4, "ElectricVoltage")]
    [InlineData(MeterType.ElectricMeter, 5, "ElectricCurrent")]
    [InlineData(MeterType.ElectricMeter, 8, "ElectricReactiveEnergy")]
    [InlineData(MeterType.GasMeter, 0, "GasVolume")]
    [InlineData(MeterType.WaterMeter, 2, "WaterVolumeGallons")]
    [InlineData(MeterType.WaterMeter, 3, "WaterPulseCount")]
    [InlineData(MeterType.HeatingMeter, 0, "HeatingEnergy")]
    public void WhenAMeterScaleIsNamed_ThenTheNameHasTheMeterTypeAndTheQuantity(MeterType meterType, int scale, string expected)
    {
        // Act
        var name = ZWaveSensorMapping.GetMeterName(meterType, scale);

        // Assert
        Assert.Equal(expected, name);
    }
}
