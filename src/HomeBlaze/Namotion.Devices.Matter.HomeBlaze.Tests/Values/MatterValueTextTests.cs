using HomeBlaze.Components.Abstractions.TimeZones;
using Namotion.Devices.Matter.HomeBlaze.Values;
using Namotion.Matter.Clusters;
using Namotion.Matter.Values;

namespace Namotion.Devices.Matter.HomeBlaze.Tests.Values;

public class MatterValueTextTests
{
    private static readonly TimeZoneDisplayService PlusTwo = CreateTimeZone();

    [Fact]
    public void WhenValueIsNull_ThenTextIsNull()
    {
        // Act
        var text = MatterValueText.Format(null, null, PlusTwo);

        // Assert
        Assert.Null(text);
    }

    [Fact]
    public void WhenValueIsAPrimitive_ThenTextIsInvariant()
    {
        // Act & Assert
        Assert.Equal("true", MatterValueText.Format(true, null, PlusTwo));
        Assert.Equal("1234", MatterValueText.Format((ushort)1234, null, PlusTwo));
        Assert.Equal("-12.5", MatterValueText.Format(-12.5f, null, PlusTwo));
        Assert.Equal("Living Room", MatterValueText.Format("Living Room", null, PlusTwo));
        Assert.Equal("0A0BFF", MatterValueText.Format(new byte[] { 0x0A, 0x0B, 0xFF }, null, PlusTwo));
    }

    [Fact]
    public void WhenValueIsATime_ThenTextIsInTheViewersTimeZone()
    {
        // Arrange
        var time = new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.Zero);

        // Act
        var text = MatterValueText.Format(time, null, PlusTwo);

        // Assert
        Assert.Equal(PlusTwo.Format(time), text);
        Assert.EndsWith("+02:00", text, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenValueIsALocalTime_ThenTextIsTheDateAndTimeWithoutOffset()
    {
        // Act
        var text = MatterValueText.Format(new DateTime(2026, 11, 29, 7, 30, 0, DateTimeKind.Unspecified), null, PlusTwo);

        // Assert
        Assert.Equal("2026-11-29 07:30:00", text);
    }

    [Theory]
    [InlineData(300, "5m")]
    [InlineData(5400, "1h30m")]
    [InlineData(93600, "1d2h")]
    [InlineData(0.5, "500ms")]
    public void WhenValueIsADuration_ThenTextHasTheUnitsTheOperationDialogAccepts(double seconds, string expected)
    {
        // Act
        var text = MatterValueText.Format(TimeSpan.FromSeconds(seconds), null, PlusTwo);

        // Assert
        Assert.Equal(expected, text);
    }

    [Fact]
    public void WhenAStructHasAbsentAndNullFields_ThenTextShowsTheNullFieldsAndLeavesOutTheAbsentOnes()
    {
        // Arrange
        var reset = new ElectricalEnergyMeasurement.CumulativeEnergyResetStruct
        {
            ImportedResetTimestamp = new DateTimeOffset(2000, 1, 1, 0, 5, 0, TimeSpan.Zero),
            ExportedResetTimestamp = new Optional<DateTimeOffset?>(null)
        };

        // Act
        var text = MatterValueText.Format(reset, null, PlusTwo);

        // Assert
        Assert.Equal("{importedResetTimestamp: 300, exportedResetTimestamp: null}", text);
    }

    [Fact]
    public void WhenValueIsAnEnum_ThenTextHasItsNameAndNumber()
    {
        // Act & Assert
        Assert.Equal("Toggle (2)", MatterValueText.Format(OnOff.StartUpOnOffEnum.Toggle, null, PlusTwo));
        Assert.Equal("AcceptOnlyWhenOn (1)", MatterValueText.Format(OnOff.OnOffControlBitmap.AcceptOnlyWhenOn, null, PlusTwo));
        Assert.Equal("7", MatterValueText.Format((OnOff.StartUpOnOffEnum)7, null, PlusTwo));
    }

    [Fact]
    public void WhenValueIsAListOfStructs_ThenTextHasTheServerFieldNames()
    {
        // Arrange
        IReadOnlyList<Descriptor.DeviceTypeStruct> deviceTypes =
        [
            new Descriptor.DeviceTypeStruct { DeviceType = 256, Revision = 1 },
            new Descriptor.DeviceTypeStruct { DeviceType = 19, Revision = 3 }
        ];

        // Act
        var text = MatterValueText.Format(deviceTypes, null, PlusTwo);

        // Assert
        Assert.Equal("[{deviceType: 256, revision: 1}, {deviceType: 19, revision: 3}]", text);
    }

    [Fact]
    public void WhenValueIsAListOfNumbers_ThenTextListsThem()
    {
        // Act
        var text = MatterValueText.Format((IReadOnlyList<uint>)[6, 8, 29], null, PlusTwo);

        // Assert
        Assert.Equal("[6, 8, 29]", text);
    }

    [Theory]
    [InlineData("AttributeList")]
    [InlineData("AcceptedCommandList")]
    [InlineData("GeneratedCommandList")]
    [InlineData("EventList")]
    [InlineData("ServerList")]
    [InlineData("ClientList")]
    public void WhenValueIsAnIdListAttribute_ThenTextListsTheIdsInHex(string attributeName)
    {
        // Act
        var text = MatterValueText.Format((IReadOnlyList<uint>)[0x0000, 0x4001, 0xFFFB, 0xFFF10001], attributeName, PlusTwo);

        // Assert
        Assert.Equal("[0x0000, 0x4001, 0xFFFB, 0xFFF10001]", text);
    }

    [Theory]
    [InlineData("VendorId", (ushort)0xFFF1, "0xFFF1")]
    [InlineData("ProductId", (ushort)0x8000, "0x8000")]
    [InlineData("HardwareVersion", (ushort)32768, "32768")]
    public void WhenValueIsAVendorOrProductId_ThenTextIsHex(string attributeName, ushort value, string expected)
    {
        // Act
        var text = MatterValueText.Format(value, attributeName, PlusTwo);

        // Assert
        Assert.Equal(expected, text);
    }

    [Fact]
    public void WhenAnIdListIsEmpty_ThenTextIsEmptyBrackets()
    {
        // Act
        var text = MatterValueText.Format((IReadOnlyList<uint>)[], "AttributeList", PlusTwo);

        // Assert
        Assert.Equal("[]", text);
    }

    [Fact]
    public void WhenListOfNumbersIsNoIdListAttribute_ThenTextStaysDecimal()
    {
        // Act
        var text = MatterValueText.Format((IReadOnlyList<uint>)[6, 8, 29], "PartsList", PlusTwo);

        // Assert
        Assert.Equal("[6, 8, 29]", text);
    }

    private static TimeZoneDisplayService CreateTimeZone()
    {
        var timeZone = new TimeZoneDisplayService();
        timeZone.SetResolved(TimeZonePreference.Specific("Test+2"), TimeZoneInfo.CreateCustomTimeZone("Test+2", TimeSpan.FromHours(2), "Test+2", "Test+2"));
        return timeZone;
    }
}
