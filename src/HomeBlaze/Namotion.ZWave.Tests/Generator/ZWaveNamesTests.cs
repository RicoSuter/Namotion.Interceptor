extern alias ZWaveGenerator;

using ZWaveGenerator::Namotion.ZWave.Generator;

namespace Namotion.ZWave.Tests.Generator;

public class ZWaveNamesTests
{
    [Theory]
    [InlineData("Meter Type", "MeterType")]
    [InlineData("SWITCH_BINARY_REPORT", "SwitchBinaryReport")]
    [InlineData("Off (0%)", "Off")]
    [InlineData("Temperature (version 1)", "Temperature")]
    [InlineData("Z-Wave Library Type", "ZWaveLibraryType")]
    [InlineData("NodeID", "NodeId")]
    [InlineData("CO2-level", "Co2Level")]
    [InlineData("M.S.T", "MST")]
    [InlineData("Replace/recharge", "ReplaceRecharge")]
    [InlineData("1 time", "Value1Time")]
    [InlineData("ZWAVEPLUS_INFO_REPORT", "ZWavePlusInfoReport")]
    [InlineData("ZWAVE_LONG_RANGE", "ZWaveLongRange")]
    [InlineData("NODE_TYPE_ZWAVEPLUS_FOR_IP_GATEWAY", "NodeTypeZWavePlusForIpGateway")]
    [InlineData("zwave zwaveplus", "ZWaveZWavePlus")]
    [InlineData("ZWave Alarm Type", "ZWaveAlarmType")]
    [InlineData("Zwave", "ZWave")]
    public void WhenConvertingANameToPascalCase_ThenItIsAnIdentifier(string name, string expected)
    {
        // Act
        var identifier = ZWaveNames.ToPascalCase(name);

        // Assert
        Assert.Equal(expected, identifier);
    }

    [Theory]
    [InlineData("SwitchBinary", "SWITCH_BINARY_SET", "SwitchBinarySet")]
    [InlineData("Notification", "EVENT_SUPPORTED_REPORT", "NotificationEventSupportedReport")]
    public void WhenNamingACommand_ThenItStartsWithTheCommandClassName(string commandClass, string command, string expected)
    {
        // Act
        var typeName = ZWaveNames.CommandTypeName(commandClass, command);

        // Assert
        Assert.Equal(expected, typeName);
    }

    [Theory]
    [InlineData("Reserved", true)]
    [InlineData("Reserved2", true)]
    [InlineData("Res", true)]
    [InlineData("Res3", true)]
    [InlineData("Resolution", false)]
    public void WhenCheckingForAReservedName_ThenOnlyReservedNamesMatch(string name, bool expected)
    {
        // Act
        var isReserved = ZWaveNames.IsReserved(name);

        // Assert
        Assert.Equal(expected, isReserved);
    }

    [Fact]
    public void WhenNamingACommandClass_ThenThePrefixIsRemoved()
    {
        // Act
        var sensor = ZWaveNames.CommandClassName("COMMAND_CLASS_SENSOR_MULTILEVEL");
        var plusInfo = ZWaveNames.CommandClassName("COMMAND_CLASS_ZWAVEPLUS_INFO");

        // Assert
        Assert.Equal("SensorMultilevel", sensor);
        Assert.Equal("ZWavePlusInfo", plusInfo);
    }
}
