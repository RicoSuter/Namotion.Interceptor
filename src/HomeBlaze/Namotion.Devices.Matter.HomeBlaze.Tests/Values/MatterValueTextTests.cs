using Namotion.Devices.Matter.HomeBlaze.Values;
using Namotion.Matter.Clusters;
using Namotion.Matter.Values;

namespace Namotion.Devices.Matter.HomeBlaze.Tests.Values;

public class MatterValueTextTests
{
    [Fact]
    public void WhenValueIsNull_ThenTextIsNull()
    {
        // Act
        var text = MatterValueText.Format(null);

        // Assert
        Assert.Null(text);
    }

    [Fact]
    public void WhenValueIsAPrimitive_ThenTextIsInvariant()
    {
        // Act & Assert
        Assert.Equal("true", MatterValueText.Format(true));
        Assert.Equal("1234", MatterValueText.Format((ushort)1234));
        Assert.Equal("-12.5", MatterValueText.Format(-12.5f));
        Assert.Equal("Living Room", MatterValueText.Format("Living Room"));
        Assert.Equal("0A0BFF", MatterValueText.Format(new byte[] { 0x0A, 0x0B, 0xFF }));
    }

    [Fact]
    public void WhenValueIsATime_ThenTextIsTheDateAndTimeWithItsOffset()
    {
        // Act & Assert
        Assert.Equal("2026-11-29 10:00:00 +00:00", MatterValueText.Format(new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.Zero)));
        Assert.Equal("2026-11-29 10:00:00.25 +00:00", MatterValueText.Format(new DateTimeOffset(2026, 11, 29, 10, 0, 0, 250, TimeSpan.Zero)));
    }

    [Fact]
    public void WhenValueIsALocalTime_ThenTextIsTheDateAndTimeWithoutOffset()
    {
        // Act
        var text = MatterValueText.Format(new DateTime(2026, 11, 29, 7, 30, 0, DateTimeKind.Unspecified));

        // Assert
        Assert.Equal("2026-11-29 07:30:00", text);
    }

    [Theory]
    [InlineData(300, "00:05:00")]
    [InlineData(93600, "1.02:00:00")]
    [InlineData(0.5, "00:00:00.5000000")]
    public void WhenValueIsADuration_ThenTextIsTheTimeSpanTheOperationDialogAccepts(double seconds, string expected)
    {
        // Act
        var text = MatterValueText.Format(TimeSpan.FromSeconds(seconds));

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
        var text = MatterValueText.Format(reset);

        // Assert
        Assert.Equal("{importedResetTimestamp: 300, exportedResetTimestamp: null}", text);
    }

    [Fact]
    public void WhenValueIsAnEnum_ThenTextHasItsNameAndNumber()
    {
        // Act & Assert
        Assert.Equal("Toggle (2)", MatterValueText.Format(OnOff.StartUpOnOffEnum.Toggle));
        Assert.Equal("AcceptOnlyWhenOn (1)", MatterValueText.Format(OnOff.OnOffControlBitmap.AcceptOnlyWhenOn));
        Assert.Equal("7", MatterValueText.Format((OnOff.StartUpOnOffEnum)7));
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
        var text = MatterValueText.Format(deviceTypes);

        // Assert
        Assert.Equal("[{deviceType: 256, revision: 1}, {deviceType: 19, revision: 3}]", text);
    }

    [Fact]
    public void WhenValueIsAListOfNumbers_ThenTextListsThem()
    {
        // Act
        var text = MatterValueText.Format((IReadOnlyList<uint>)[6, 8, 29]);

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
        var text = MatterValueText.Format((IReadOnlyList<uint>)[0x0000, 0x4001, 0xFFFB, 0xFFF10001], attributeName);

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
        var text = MatterValueText.Format(value, attributeName);

        // Assert
        Assert.Equal(expected, text);
    }

    [Fact]
    public void WhenAnIdListIsEmpty_ThenTextIsEmptyBrackets()
    {
        // Act
        var text = MatterValueText.Format((IReadOnlyList<uint>)[], "AttributeList");

        // Assert
        Assert.Equal("[]", text);
    }

    [Fact]
    public void WhenListOfNumbersIsNoIdListAttribute_ThenTextStaysDecimal()
    {
        // Act
        var text = MatterValueText.Format((IReadOnlyList<uint>)[6, 8, 29], "PartsList");

        // Assert
        Assert.Equal("[6, 8, 29]", text);
    }
}
