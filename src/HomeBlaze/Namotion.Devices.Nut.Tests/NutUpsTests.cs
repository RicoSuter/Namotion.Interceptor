using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.Nut.Mapping;
using Namotion.Devices.Nut.Protocol;
using Xunit;

namespace Namotion.Devices.Nut.Tests;

public class NutUpsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);

    private static Dictionary<string, string> FullVariables(string status = "OL CHRG") => new()
    {
        ["battery.charge"] = "95",
        ["battery.runtime"] = "1830",
        ["battery.voltage"] = "24.1",
        ["ups.realpower"] = "168",
        ["ups.load"] = "023",
        ["ups.power"] = "230",
        ["ups.realpower.nominal"] = "1000",
        ["ups.power.nominal"] = "1600",
        ["input.voltage"] = "0230.0",
        ["output.voltage"] = "229.5",
        ["input.frequency"] = "50.1",
        ["output.frequency"] = "49.9",
        ["ups.temperature"] = "31.5",
        ["ups.test.result"] = "Done and passed",
        ["ups.alarm"] = "Replace battery",
        ["ups.status"] = status,
        ["device.mfr"] = "CPS",
        ["device.model"] = "CP1600EPFCLCD",
        ["device.serial"] = "CXXKT2000123",
        ["ups.firmware"] = "CR01.802.0",
    };

    private static NutUps CreateUps(Dictionary<string, string> variables)
    {
        var ups = new NutUps("cyberpower");
        ups.Update("CyberPower \"Main\" UPS", variables, Now, NullLogger.Instance);
        return ups;
    }

    [Fact]
    public void WhenVariablesAreApplied_ThenReadingsAreMapped()
    {
        // Arrange & Act
        var ups = CreateUps(FullVariables());

        // Assert
        Assert.Equal("cyberpower", ups.Name);
        Assert.Equal("CyberPower \"Main\" UPS", ups.Description);
        Assert.Equal("CyberPower \"Main\" UPS", ups.Title);
        Assert.Equal(0.95m, ups.BatteryLevel);
        Assert.Equal(new TimeSpan(0, 30, 30), ups.RemainingBatteryRuntime);
        Assert.Equal(168m, ups.Power);
        Assert.Equal(0.23m, ups.Load);
        Assert.Equal(230m, ups.ApparentPower);
        Assert.Equal(1000m, ups.NominalPower);
        Assert.Equal(1600m, ups.NominalApparentPower);
        Assert.Equal(230.0m, ups.InputVoltage);
        Assert.Equal(229.5m, ups.OutputVoltage);
        Assert.Equal(24.1m, ups.BatteryVoltage);
        Assert.Equal("Replace battery", ups.Alarm);
        Assert.Equal(50.1m, ups.InputFrequency);
        Assert.Equal(49.9m, ups.OutputFrequency);
        Assert.Equal("Done and passed", ups.SelfTestResult);
        Assert.Equal(31.5m, ups.Temperature);
        Assert.Equal("CPS", ups.Manufacturer);
        Assert.Equal("CP1600EPFCLCD", ups.Model);
        Assert.Equal("CXXKT2000123", ups.SerialNumber);
        Assert.Equal("CR01.802.0", ups.SoftwareVersion);
        Assert.Null(ups.ProductCode);
        Assert.Null(ups.HardwareRevision);
        Assert.Null(ups.AvailableSoftwareUpdate);
        Assert.Null(ups.TotalConsumedEnergy);
        Assert.True(ups.IsConnected);
        Assert.Equal(Now, ups.LastUpdated);
    }

    [Fact]
    public void WhenDescriptionIsBlank_ThenTitleIsName()
    {
        // Arrange & Act
        var ups = new NutUps("cyberpower");
        ups.Update(" ", FullVariables(), Now, NullLogger.Instance);

        // Assert
        Assert.Equal("cyberpower", ups.Title);
    }

    [Fact]
    public void WhenServerListsNoDescription_ThenDescriptionIsNullAndTitleIsName()
    {
        // Arrange & Act
        var ups = new NutUps("cyberpower");
        ups.Update("Description unavailable", FullVariables(), Now, NullLogger.Instance);

        // Assert
        Assert.Null(ups.Description);
        Assert.Equal("cyberpower", ups.Title);
    }

    [Fact]
    public void WhenTextValuesExceedTheLimit_ThenTheyAreTruncated()
    {
        // Arrange
        var longText = new string('x', NutLineParser.MaxTextLength + 1);
        var variables = FullVariables("OL " + longText);
        foreach (var key in new[] { "ups.alarm", "ups.test.result", "device.mfr", "device.model", "device.serial", "ups.firmware" })
        {
            variables[key] = longText;
        }

        var ups = new NutUps("cyberpower");

        // Act
        ups.Update(longText, variables, Now, NullLogger.Instance);

        // Assert
        Assert.All(
            [ups.Description, ups.StatusFlags, ups.Alarm, ups.SelfTestResult, ups.Manufacturer, ups.Model, ups.SerialNumber, ups.SoftwareVersion],
            value => Assert.Equal(NutLineParser.MaxTextLength, value!.Length));
        Assert.True(ups.IsOnline);
    }

    [Fact]
    public void WhenStatusIsOnlineCharging_ThenFlagsAreMapped()
    {
        // Arrange & Act
        var ups = CreateUps(FullVariables("OL CHRG"));

        // Assert
        Assert.True(ups.IsOnline);
        Assert.False(ups.IsRunningOnBattery);
        Assert.False(ups.IsBatteryLow);
        Assert.False(ups.IsBatteryReplacementNeeded);
        Assert.False(ups.IsOverloaded);
        Assert.Equal("OL CHRG", ups.StatusFlags);
        Assert.Equal("BatteryChargingFull", ups.IconName);
        Assert.Equal("Success", ups.IconColor);
    }

    [Fact]
    public void WhenStatusIsOnBatteryLow_ThenBatteryFlagsAreTrue()
    {
        // Arrange & Act
        var ups = CreateUps(FullVariables("OB DISCHRG LB"));

        // Assert
        Assert.True(ups.IsRunningOnBattery);
        Assert.True(ups.IsBatteryLow);
        Assert.False(ups.IsOnline);
        Assert.Equal("BatteryAlert", ups.IconName);
        Assert.Equal("Error", ups.IconColor);
    }

    [Fact]
    public void WhenOnBatteryAndNotLow_ThenIconColorIsWarning()
    {
        // Arrange & Act
        var ups = CreateUps(FullVariables("OB DISCHRG"));

        // Assert
        Assert.Equal("Warning", ups.IconColor);
    }

    [Fact]
    public void WhenStatusHasReplaceBatteryAndOverload_ThenFlagsAreTrue()
    {
        // Arrange & Act
        var ups = CreateUps(FullVariables("OL RB OVER"));

        // Assert
        Assert.True(ups.IsBatteryReplacementNeeded);
        Assert.True(ups.IsOverloaded);
    }

    [Fact]
    public void WhenStatusIsMissing_ThenLiveReadingsAreNullAndIdentityStays()
    {
        // Arrange
        var ups = CreateUps(FullVariables());
        var variables = FullVariables();
        variables.Remove("ups.status");
        var later = Now.AddSeconds(10);

        // Act
        ups.Update("New description", variables, later, NullLogger.Instance);

        // Assert
        AssertLiveReadingsAreNull(ups);
        Assert.Equal("CPS", ups.Manufacturer);
        Assert.Equal("New description", ups.Description);
        Assert.True(ups.IsConnected);
        Assert.Equal(later, ups.LastUpdated);
    }

    [Fact]
    public void WhenMarkedStale_ThenLiveReadingsAreNullAndIdentityStays()
    {
        // Arrange
        var ups = CreateUps(FullVariables());

        // Act
        ups.MarkStale();

        // Assert
        AssertLiveReadingsAreNull(ups);
        Assert.Equal("CPS", ups.Manufacturer);
        Assert.Equal("CP1600EPFCLCD", ups.Model);
        Assert.Equal("CXXKT2000123", ups.SerialNumber);
        Assert.Equal("CR01.802.0", ups.SoftwareVersion);
        Assert.Equal("CyberPower \"Main\" UPS", ups.Description);
        Assert.False(ups.IsConnected);
        Assert.Equal(Now, ups.LastUpdated);
        Assert.Null(ups.IconColor);
    }

    [Theory]
    [InlineData("n/a", null)]
    [InlineData("", null)]
    [InlineData(" ", null)]
    [InlineData("1,5", null)]
    [InlineData(" 12", 12.0)]
    [InlineData("0230.0", 230.0)]
    public void WhenValueIsParsed_ThenNumberOrNullIsReturned(string value, double? expected)
    {
        // Arrange & Act
        var result = NutVariableMapper.ParseDecimal(value);

        // Assert
        Assert.Equal(expected is { } number ? (decimal)number : null, result);
    }

    [Fact]
    public void WhenValueIsNotANumber_ThenReadingIsNull()
    {
        // Arrange
        var variables = FullVariables();
        variables["input.voltage"] = "n/a";
        variables["battery.charge"] = "";
        variables["battery.runtime"] = "99999999999999999999";

        // Act
        var ups = CreateUps(variables);

        // Assert
        Assert.Null(ups.InputVoltage);
        Assert.Null(ups.BatteryLevel);
        Assert.Null(ups.RemainingBatteryRuntime);
    }

    [Fact]
    public void WhenVariableIsMissing_ThenReadingIsNull()
    {
        // Arrange
        var variables = FullVariables();
        variables.Remove("ups.temperature");

        // Act
        var ups = CreateUps(variables);

        // Assert
        Assert.Null(ups.Temperature);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("n/a")]
    public void WhenRealPowerIsMissingOrUnparseable_ThenPowerIsComputedFromLoadAndNominalPower(string? realPower)
    {
        // Arrange
        var variables = FullVariables();
        if (realPower is null)
        {
            variables.Remove("ups.realpower");
        }
        else
        {
            variables["ups.realpower"] = realPower;
        }

        variables["ups.load"] = "23";
        variables["ups.realpower.nominal"] = "960";

        // Act
        var ups = CreateUps(variables);

        // Assert
        Assert.Equal(220.8m, ups.Power);
    }

    [Theory]
    [InlineData("100000000000000000", "100000000000000")]
    [InlineData("-5", "1000")]
    [InlineData("5000", "1000")]
    [InlineData("23", "20000000")]
    [InlineData("23", "-1")]
    public void WhenLoadOrNominalPowerIsOutOfRange_ThenPowerIsNull(string load, string nominalPower)
    {
        // Arrange
        var variables = FullVariables();
        variables.Remove("ups.realpower");
        variables["ups.load"] = load;
        variables["ups.realpower.nominal"] = nominalPower;

        // Act
        var ups = CreateUps(variables);

        // Assert
        Assert.Null(ups.Power);
        Assert.Equal(230m, ups.ApparentPower);
        Assert.Equal(230.0m, ups.InputVoltage);
        Assert.Equal(Now, ups.LastUpdated);
    }

    [Theory]
    [InlineData("ups.load")]
    [InlineData("ups.realpower.nominal")]
    public void WhenRealPowerAndLoadOrNominalPowerAreMissing_ThenPowerIsNull(string missingKey)
    {
        // Arrange
        var variables = FullVariables();
        variables.Remove("ups.realpower");
        variables.Remove(missingKey);

        // Act
        var ups = CreateUps(variables);

        // Assert
        Assert.Null(ups.Power);
    }

    [Theory]
    [InlineData("OL CHRG", "OL", true)]
    [InlineData("OL CHRG", "O", false)]
    [InlineData("OL  CHRG", "CHRG", true)]
    [InlineData("", "OL", false)]
    public void WhenStatusIsChecked_ThenTokensAreMatchedWhole(string status, string token, bool expected)
    {
        // Arrange & Act
        var result = NutVariableMapper.HasStatusToken(status, token);

        // Assert
        Assert.Equal(expected, result);
    }

    private static void AssertLiveReadingsAreNull(NutUps ups)
    {
        Assert.Null(ups.BatteryLevel);
        Assert.Null(ups.IsBatteryLow);
        Assert.Null(ups.IsRunningOnBattery);
        Assert.Null(ups.IsBatteryReplacementNeeded);
        Assert.Null(ups.RemainingBatteryRuntime);
        Assert.Null(ups.Power);
        Assert.Null(ups.Load);
        Assert.Null(ups.ApparentPower);
        Assert.Null(ups.NominalPower);
        Assert.Null(ups.NominalApparentPower);
        Assert.Null(ups.InputVoltage);
        Assert.Null(ups.OutputVoltage);
        Assert.Null(ups.BatteryVoltage);
        Assert.Null(ups.IsOnline);
        Assert.Null(ups.IsOverloaded);
        Assert.Null(ups.StatusFlags);
        Assert.Null(ups.Alarm);
        Assert.Null(ups.InputFrequency);
        Assert.Null(ups.OutputFrequency);
        Assert.Null(ups.SelfTestResult);
        Assert.Null(ups.Temperature);
    }
}
