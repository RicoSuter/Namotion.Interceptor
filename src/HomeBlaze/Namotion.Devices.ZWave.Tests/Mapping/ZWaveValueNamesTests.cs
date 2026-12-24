using System.Collections.Immutable;
using Namotion.Devices.ZWave.Mapping;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave.Tests.Mapping;

public class ZWaveValueNamesTests
{
    [Theory]
    [InlineData(13, null, "ThermostatSetpoint-13-Value")]
    [InlineData(null, 3, "ThermostatSetpoint-Value-Scale3")]
    public void WhenNamingAValue_ThenTheNameHasTheReportIdTheNumberOfEachKeyTheValueIdAndItsScale(int? keyNumber, int? scale, string expected)
    {
        // Arrange
        ImmutableArray<ZWaveReportValue> values = keyNumber is null ? [] : [new ZWaveReportValue { Id = "SetpointType", Label = "Setpoint Type", Number = keyNumber, IsKey = true }];

        // Act
        var name = ZWaveValueNames.GetValueName(ZWaveValueNames.GetReportName("ThermostatSetpoint", values), new ZWaveReportValue { Id = "Value", Label = "Value", Number = 21.5m, Scale = scale });

        // Assert
        Assert.Equal(expected, name);
    }

    [Fact]
    public void WhenLabelingAValueWithAnUnnamedKey_ThenTheLabelHasTheNumberOfTheKey()
    {
        // Arrange
        var value = new ZWaveReportValue { Id = "Value", Label = "Value", Number = 21.5m };
        ImmutableArray<ZWaveReportValue> values = [new ZWaveReportValue { Id = "SetpointType", Label = "Setpoint Type", Number = 13m, IsKey = true }, value];

        // Act
        var label = ZWaveValueNames.GetLabel("Thermostat Setpoint", values, value);

        // Assert
        Assert.Equal("Thermostat Setpoint 13", label);
    }
}
