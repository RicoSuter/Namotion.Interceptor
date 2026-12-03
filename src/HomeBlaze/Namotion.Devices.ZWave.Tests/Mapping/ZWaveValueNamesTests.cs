using System.Collections.Immutable;
using Namotion.Devices.ZWave.Mapping;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave.Tests.Mapping;

public class ZWaveValueNamesTests
{
    [Theory]
    [InlineData("Heating1", 1, 0, "ThermostatSetpoint-Heating1-Value-Scale0")]
    [InlineData(null, 13, null, "ThermostatSetpoint-13-Value")]
    [InlineData(null, null, 3, "ThermostatSetpoint-Value-Scale3")]
    public void WhenNamingAValue_ThenTheNameHasTheReportIdTheTextIdOrNumberOfEachKeyTheValueIdAndItsScale(string? keyTextId, int? keyNumber, int? scale, string expected)
    {
        // Arrange
        ImmutableArray<ZWaveReportValue> values = keyNumber is null ? [] : [new ZWaveReportValue { Id = "SetpointType", Label = "Setpoint Type", Number = keyNumber, TextId = keyTextId, IsKey = true }];

        // Act
        var name = ZWaveValueNames.GetValueName(ZWaveValueNames.GetReportName("ThermostatSetpoint", values), new ZWaveReportValue { Id = "Value", Label = "Value", Number = 21.5m, Scale = scale });

        // Assert
        Assert.Equal(expected, name);
    }

    [Theory]
    [InlineData("Heating 1", 1, 1, "°C", 0, "Thermostat Setpoint Heating 1 (°C)")]
    [InlineData(null, 13, 1, null, null, "Thermostat Setpoint 13")]
    [InlineData(null, null, 2, "°C", null, "Thermostat Setpoint Value")]
    [InlineData(null, null, 1, null, 3, "Thermostat Setpoint scale 3")]
    public void WhenLabelingAValue_ThenTheLabelHasTheTextOrNumberOfEachKeyItsFieldBesideOtherValuesAndTheUnitOrNumberOfItsScale(string? keyText, int? keyNumber, int valueCount, string? unit, int? scale, string expected)
    {
        // Arrange
        var value = new ZWaveReportValue { Id = "Value", Label = "Value", Number = 21.5m, Unit = unit, Scale = scale };
        var values = ImmutableArray.CreateBuilder<ZWaveReportValue>();
        if (keyNumber is not null)
        {
            values.Add(new ZWaveReportValue { Id = "SetpointType", Label = "Setpoint Type", Number = keyNumber, Text = keyText, IsKey = true });
        }

        values.Add(value);
        if (valueCount > 1)
        {
            values.Add(new ZWaveReportValue { Id = "Other", Label = "Other", Number = 1m });
        }

        // Act
        var label = ZWaveValueNames.GetLabel("Thermostat Setpoint", values.ToImmutable(), value);

        // Assert
        Assert.Equal(expected, label);
    }
}
