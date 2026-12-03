extern alias ZWaveGenerator;

using System.Xml.Linq;
using ZWaveGenerator::Namotion.ZWave.Generator;
using ZWaveGenerator::Namotion.ZWave.Generator.Model;

namespace Namotion.ZWave.Tests.Generator;

public class ZWaveXmlReaderTests
{
    private const string ComponentCommandClass = """
        <cmd_class key="0xF0" version="1" name="COMMAND_CLASS_TEST">
          <cmd key="0x01" name="TEST_GET"><param key="0x00" name="Component" type="BYTE" /></cmd>
          <cmd key="0x02" name="TEST_SET">
            <param key="0x00" name="Properties1" type="STRUCT_BYTE"><bitfield key="0x00" fieldname="Count" fieldmask="0x1F" /></param>
            <variant_group key="0x01" name="vg1" paramOffs="0x00" sizemask="0x1F" sizeoffs="0x00">
              <param key="0x00" name="Component" type="BYTE" />
              <param key="0x01" name="Value" type="BYTE" />
            </variant_group>
          </cmd>
        </cmd_class>
        """;

    private const string SwitchBinary = """
        <cmd_class key="0x25" version="1" name="COMMAND_CLASS_SWITCH_BINARY" help="Command Class Binary Switch">
          <cmd key="0x01" name="SWITCH_BINARY_SET"><param key="0x00" name="Switch Value" type="BYTE" /></cmd>
          <cmd key="0x03" name="SWITCH_BINARY_REPORT"><param key="0x00" name="Value" type="BYTE" /></cmd>
        </cmd_class>
        <cmd_class key="0x25" version="2" name="COMMAND_CLASS_SWITCH_BINARY" help="Command Class Binary Switch">
          <cmd key="0x01" name="SWITCH_BINARY_SET">
            <param key="0x00" name="Target Value" type="CONST"><const key="0x00" flagname="Off (0%)" flagmask="0x00" /><const key="0x01" flagname="On (100%)" flagmask="0xFF" /></param>
            <param key="0x01" name="Duration" type="BYTE" />
          </cmd>
          <cmd key="0x03" name="SWITCH_BINARY_REPORT"><param key="0x00" name="Current Value" type="BYTE" /></cmd>
          <cmd key="0x04" name="SWITCH_BINARY_EXTRA_GET" />
        </cmd_class>
        """;

    private const string NotificationReport = """
        <cmd_class key="0x71" version="1" name="COMMAND_CLASS_NOTIFICATION"><cmd key="0x05" name="NOTIFICATION_REPORT">
          <param key="0x00" name="Properties1" type="STRUCT_BYTE"><bitflag key="0x00" flagname="Sequence" flagmask="0x80" /></param>
          <param key="0x01" name="Sequence Number" type="BYTE" />
        </cmd></cmd_class>
        """;

    [Fact]
    public void WhenALaterVersionAppendsAParameter_ThenItGetsThatVersionAsItsMinimumVersion()
    {
        // Act
        var commandClass = Read(SwitchBinary).Single();
        var set = commandClass.Commands.Single(command => command.XmlName == "SWITCH_BINARY_SET");

        // Assert
        Assert.Equal(0x25, commandClass.Id);
        Assert.Equal(2, commandClass.LatestVersion);
        Assert.Equal(1, set.MinimumVersion);
        Assert.False(set.IsOpaque);
        Assert.Collection(set.Parameters,
            parameter =>
            {
                var integer = Assert.IsType<IntegerParameter>(parameter);
                Assert.Equal(1, integer.MinimumVersion);
                Assert.Equal([new NamedValue("Off (0%)", 0x00), new NamedValue("On (100%)", 0xFF)], integer.Values);
            },
            parameter => Assert.Equal(2, parameter.MinimumVersion));
    }

    [Fact]
    public void WhenACommandAppearsInALaterVersion_ThenItsMinimumVersionIsThatVersion()
    {
        // Act
        var command = Read(SwitchBinary).Single().Commands.Single(command => command.XmlName == "SWITCH_BINARY_EXTRA_GET");

        // Assert
        Assert.Equal(2, command.MinimumVersion);
        Assert.Empty(command.Parameters);
    }

    [Fact]
    public void WhenAnOlderLayoutIsNoPrefixOfTheLatest_ThenTheCommandIsOpaque()
    {
        // Arrange
        const string xml = """
            <cmd_class key="0x8C" version="1" name="COMMAND_CLASS_GEOGRAPHIC_LOCATION"><cmd key="0x01" name="GEOGRAPHIC_LOCATION_SET"><param key="0x00" name="A" type="WORD" /></cmd></cmd_class>
            <cmd_class key="0x8C" version="2" name="COMMAND_CLASS_GEOGRAPHIC_LOCATION"><cmd key="0x01" name="GEOGRAPHIC_LOCATION_SET"><param key="0x00" name="A" type="BYTE" /><param key="0x01" name="B" type="BYTE" /></cmd></cmd_class>
            """;

        // Act
        var command = Read(xml).Single().Commands.Single();

        // Assert
        Assert.True(command.IsOpaque);
        Assert.Equal("The layout of version 1 is not a prefix of the layout of version 2.", command.OpaqueReason);
    }

    [Fact]
    public void WhenTheEntriesOfAGroupChangeBetweenVersions_ThenTheCommandIsOpaque()
    {
        // Arrange
        const string xml = """
            <cmd_class key="0x86" version="1" name="COMMAND_CLASS_VERSION"><cmd key="0x12" name="VERSION_REPORT">
              <param key="0x00" name="Count" type="BYTE" />
              <variant_group key="0x01" name="vg" paramOffs="0x00" sizemask="0xFF"><param key="0x00" name="A" type="WORD" /></variant_group>
            </cmd></cmd_class>
            <cmd_class key="0x86" version="2" name="COMMAND_CLASS_VERSION"><cmd key="0x12" name="VERSION_REPORT">
              <param key="0x00" name="Count" type="BYTE" />
              <variant_group key="0x01" name="vg" paramOffs="0x00" sizemask="0xFF"><param key="0x00" name="A" type="BYTE" /><param key="0x01" name="B" type="BYTE" /></variant_group>
            </cmd></cmd_class>
            """;

        // Act
        var command = Read(xml).Single().Commands.Single();

        // Assert
        Assert.Equal("The layout of version 1 is not a prefix of the layout of version 2.", command.OpaqueReason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenAFieldOfAGroupChangesBetweenVersions_ThenTheCommandIsOpaqueAlsoWithAReservedFieldBeforeIt(bool isReservedFirst)
    {
        // Arrange
        string CreateFields(string mask, string reservedMask)
        {
            var field = $"""<bitfield key="0x00" fieldname="Level" fieldmask="{mask}" />""";
            var reserved = $"""<bitfield key="0x01" fieldname="Reserved" fieldmask="{reservedMask}" />""";
            return isReservedFirst ? reserved + field : field + reserved;
        }

        var xml = $"""
            <cmd_class key="0x70" version="1" name="COMMAND_CLASS_TEST"><cmd key="0x01" name="TEST_REPORT">
              <param key="0x00" name="Count" type="BYTE" />
              <variant_group key="0x01" name="vg" paramOffs="0x00" sizemask="0xFF"><param key="0x00" name="Properties1" type="STRUCT_BYTE">{CreateFields("0x0F", "0xF0")}</param></variant_group>
            </cmd></cmd_class>
            <cmd_class key="0x70" version="2" name="COMMAND_CLASS_TEST"><cmd key="0x01" name="TEST_REPORT">
              <param key="0x00" name="Count" type="BYTE" />
              <variant_group key="0x01" name="vg" paramOffs="0x00" sizemask="0xFF"><param key="0x00" name="Properties1" type="STRUCT_BYTE">{CreateFields("0x1F", "0xE0")}</param></variant_group>
            </cmd></cmd_class>
            """;

        // Act
        var command = Read(xml).Single().Commands.Single();

        // Assert
        Assert.Equal("The field 'Level' of 'Properties1' in group 'vg' changes between versions.", command.OpaqueReason);
    }

    [Fact]
    public void WhenAVariantChangesFromTheRestOfThePayloadToASizeField_ThenTheCommandIsOpaque()
    {
        // Arrange
        const string xml = """
            <cmd_class key="0x70" version="1" name="COMMAND_CLASS_TEST"><cmd key="0x01" name="TEST_REPORT">
              <param key="0x00" name="Size" type="BYTE" />
              <param key="0x01" name="Value" type="VARIANT"><variant paramoffs="255" sizemask="0x00" /></param>
            </cmd></cmd_class>
            <cmd_class key="0x70" version="2" name="COMMAND_CLASS_TEST"><cmd key="0x01" name="TEST_REPORT">
              <param key="0x00" name="Size" type="BYTE" />
              <param key="0x01" name="Value" type="VARIANT"><variant paramoffs="0" sizemask="0xFF" /></param>
            </cmd></cmd_class>
            """;

        // Act
        var command = Read(xml).Single().Commands.Single();

        // Assert
        Assert.Equal("The layout of version 1 is not a prefix of the layout of version 2.", command.OpaqueReason);
    }

    [Fact]
    public void WhenOnlyTheNumberFormatOfASizeOffsetDiffers_ThenTheLayoutsMatch()
    {
        // Arrange
        const string xml = """
            <cmd_class key="0x70" version="1" name="COMMAND_CLASS_TEST"><cmd key="0x01" name="TEST_REPORT">
              <param key="0x00" name="Size" type="BYTE" />
              <param key="0x01" name="Value" type="VARIANT"><variant paramoffs="0" sizemask="0xFF" /></param>
            </cmd></cmd_class>
            <cmd_class key="0x70" version="2" name="COMMAND_CLASS_TEST"><cmd key="0x01" name="TEST_REPORT">
              <param key="0x00" name="Size" type="BYTE" />
              <param key="0x01" name="Value" type="VARIANT"><variant paramoffs="0x00" sizemask="0xFF" /></param>
            </cmd></cmd_class>
            """;

        // Act
        var command = Read(xml).Single().Commands.Single();

        // Assert
        Assert.False(command.IsOpaque);
    }

    [Fact]
    public void WhenTheCommandByteCarriesData_ThenTheCommandIsOpaqueWithItsCommandMask()
    {
        // Arrange
        const string xml = """
            <cmd_class key="0x55" version="1" name="COMMAND_CLASS_TRANSPORT_SERVICE"><cmd key="0xC0" name="COMMAND_FIRST_SEGMENT" cmd_mask="0xF8">
              <param key="0x00" name="Properties1" type="STRUCT_BYTE" cmd_mask="0x07"><bitfield key="0x00" fieldname="Datagram Size 1" fieldmask="0x07" /></param>
            </cmd></cmd_class>
            """;

        // Act
        var command = Read(xml).Single().Commands.Single();

        // Assert
        Assert.Equal("The command byte carries data (cmd_mask).", command.OpaqueReason);
        Assert.Equal(0xF8, command.CommandMask);
    }

    [Theory]
    [InlineData("0x7F", "0x40", "COMMAND_FIRST_SEGMENT has the command mask 0x7F, whose data bits are no run from bit 0.")]
    [InlineData("0xF8", "0xC1", "COMMAND_FIRST_SEGMENT has the command mask 0xF8, which does not hold its key 0xC1.")]
    public void WhenACommandMaskIsInvalid_ThenReadingFails(string mask, string key, string message)
    {
        // Arrange
        var xml = $"""<cmd_class key="0x55" version="1" name="COMMAND_CLASS_TRANSPORT_SERVICE"><cmd key="{key}" name="COMMAND_FIRST_SEGMENT" cmd_mask="{mask}" /></cmd_class>""";

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Read(xml));
        Assert.Equal(message, exception.Message);
    }

    [Fact]
    public void WhenAStructByteHasFields_ThenTheyKeepTheirKindMaskShiftAndEnumValues()
    {
        // Arrange
        const string xml = """
            <cmd_class key="0x32" version="1" name="COMMAND_CLASS_METER"><cmd key="0x01" name="METER_GET">
              <param key="0x00" name="Properties1" type="STRUCT_BYTE">
                <bitfield key="0x00" fieldname="Reserved" fieldmask="0x07" />
                <bitfield key="0x01" fieldname="Scale" fieldmask="0x38" shifter="3" />
                <fieldenum key="0x02" fieldname="Rate Type" fieldmask="0x40" shifter="6"><fieldenum value="Reserved" /><fieldenum value="Import" /></fieldenum>
                <bitflag key="0x03" flagname="Flag" flagmask="0x80" />
              </param>
            </cmd></cmd_class>
            """;

        // Act
        var parameter = Assert.IsType<StructByteParameter>(Read(xml).Single().Commands.Single().Parameters.Single());

        // Assert
        Assert.Collection(parameter.Fields,
            field => Assert.Equal((FieldKind.Bits, (byte)0x07, 0), (field.Kind, field.Mask, field.Shift)),
            field => Assert.Equal((FieldKind.Bits, (byte)0x38, 3), (field.Kind, field.Mask, field.Shift)),
            field =>
            {
                Assert.Equal((FieldKind.Enum, (byte)0x40, 6), (field.Kind, field.Mask, field.Shift));
                Assert.Equal(["Reserved", "Import"], field.EnumValues);
            },
            field => Assert.Equal((FieldKind.Flag, (byte)0x80, 7), (field.Kind, field.Mask, field.Shift)));
    }

    [Fact]
    public void WhenTheValuesOfAnEnumFieldHaveKeys_ThenEachHasItsKeyAndTheValuesBeforeAreReserved()
    {
        // Arrange
        const string xml = """
            <cmd_class key="0x64" version="1" name="COMMAND_CLASS_HUMIDITY_CONTROL_SETPOINT"><cmd key="0x02" name="HUMIDITY_CONTROL_SETPOINT_GET">
              <param key="0x00" name="Properties1" type="STRUCT_BYTE">
                <fieldenum key="0x00" fieldname="Setpoint Type" fieldmask="0x0F"><fieldenum key="0x01" value="Humidifier" /><fieldenum key="0x02" value="Dehumidifier" /></fieldenum>
                <bitfield key="0x01" fieldname="Reserved" fieldmask="0xF0" shifter="4" />
              </param>
            </cmd></cmd_class>
            """;

        // Act
        var parameter = Assert.IsType<StructByteParameter>(Read(xml).Single().Commands.Single().Parameters.Single());

        // Assert
        Assert.Equal(["Reserved", "Humidifier", "Dehumidifier"], parameter.Fields[0].EnumValues);
    }

    [Fact]
    public void WhenTheKeysOfAnEnumFieldDescend_ThenReadingFails()
    {
        // Arrange
        const string xml = """
            <cmd_class key="0x64" version="1" name="COMMAND_CLASS_HUMIDITY_CONTROL_SETPOINT"><cmd key="0x02" name="HUMIDITY_CONTROL_SETPOINT_GET">
              <param key="0x00" name="Properties1" type="STRUCT_BYTE">
                <fieldenum key="0x00" fieldname="Setpoint Type" fieldmask="0x0F"><fieldenum key="0x02" value="Dehumidifier" /><fieldenum key="0x01" value="Humidifier" /></fieldenum>
                <bitfield key="0x01" fieldname="Reserved" fieldmask="0xF0" shifter="4" />
              </param>
            </cmd></cmd_class>
            """;

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Read(xml));
        Assert.Equal("Field 'Setpoint Type' has the value key 0x01 after an equal or higher one.", exception.Message);
    }

    [Fact]
    public void WhenTheKeyOfAnEnumFieldIsWiderThanTheField_ThenReadingFails()
    {
        // Arrange
        const string xml = """
            <cmd_class key="0x64" version="1" name="COMMAND_CLASS_HUMIDITY_CONTROL_SETPOINT"><cmd key="0x02" name="HUMIDITY_CONTROL_SETPOINT_GET">
              <param key="0x00" name="Properties1" type="STRUCT_BYTE">
                <fieldenum key="0x00" fieldname="Setpoint Type" fieldmask="0x0F"><fieldenum key="0x10" value="Humidifier" /></fieldenum>
                <bitfield key="0x01" fieldname="Reserved" fieldmask="0xF0" shifter="4" />
              </param>
            </cmd></cmd_class>
            """;

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Read(xml));
        Assert.Equal("Field 'Setpoint Type' has the value key 0x10, which does not fit its mask 0x0F.", exception.Message);
    }

    [Fact]
    public void WhenAFieldIsAddedOrWidenedInALaterVersion_ThenItKeepsItsVersionAndMasks()
    {
        // Arrange
        const string xml = """
            <cmd_class key="0x32" version="2" name="COMMAND_CLASS_METER"><cmd key="0x01" name="METER_GET">
              <param key="0x00" name="Properties1" type="STRUCT_BYTE">
                <bitfield key="0x00" fieldname="Reserved" fieldmask="0x07" />
                <bitfield key="0x01" fieldname="Scale" fieldmask="0x18" shifter="3" />
                <bitfield key="0x02" fieldname="Reserved2" fieldmask="0xE0" shifter="5" />
              </param>
            </cmd></cmd_class>
            <cmd_class key="0x32" version="3" name="COMMAND_CLASS_METER"><cmd key="0x01" name="METER_GET">
              <param key="0x00" name="Properties1" type="STRUCT_BYTE">
                <bitfield key="0x00" fieldname="Reserved" fieldmask="0x07" />
                <bitfield key="0x01" fieldname="Scale" fieldmask="0x38" shifter="3" />
                <bitfield key="0x02" fieldname="Reserved2" fieldmask="0xC0" shifter="6" />
              </param>
            </cmd></cmd_class>
            <cmd_class key="0x32" version="4" name="COMMAND_CLASS_METER"><cmd key="0x01" name="METER_GET">
              <param key="0x00" name="Properties1" type="STRUCT_BYTE">
                <bitfield key="0x00" fieldname="Reserved" fieldmask="0x07" />
                <bitfield key="0x01" fieldname="Scale" fieldmask="0x38" shifter="3" />
                <bitfield key="0x02" fieldname="Rate Type" fieldmask="0xC0" shifter="6" />
              </param>
            </cmd></cmd_class>
            """;

        // Act
        var parameter = Assert.IsType<StructByteParameter>(Read(xml).Single().Commands.Single().Parameters.Single());

        // Assert
        var scale = parameter.Fields.Single(field => field.XmlName == "Scale");
        var rateType = parameter.Fields.Single(field => field.XmlName == "Rate Type");
        Assert.Equal(2, scale.MinimumVersion);
        Assert.Equal([new FieldVersionMask(2, 0x18), new FieldVersionMask(3, 0x38)], scale.VersionMasks);
        Assert.Equal(4, rateType.MinimumVersion);
        Assert.Equal([new FieldVersionMask(4, 0xC0)], rateType.VersionMasks);
    }

    [Theory]
    [InlineData("Meter Type", 1)]
    [InlineData("Reserved", 2)]
    public void WhenAnOlderVersionHasAnIntegerInPlaceOfTheFields_ThenOnlyTheFieldOfItsValueHasThatVersion(string integerName, byte expectedTypeVersion)
    {
        // Arrange
        var xml = $"""
            <cmd_class key="0x32" version="1" name="COMMAND_CLASS_METER"><cmd key="0x02" name="METER_REPORT">
              <param key="0x00" name="{integerName}" type="BYTE" />
            </cmd></cmd_class>
            <cmd_class key="0x32" version="2" name="COMMAND_CLASS_METER"><cmd key="0x02" name="METER_REPORT">
              <param key="0x00" name="Properties1" type="STRUCT_BYTE">
                <bitfield key="0x00" fieldname="Meter Type" fieldmask="0x1F" />
                <bitfield key="0x01" fieldname="Rate Type" fieldmask="0x60" shifter="5" />
                <bitflag key="0x02" flagname="Scale Bit 2" flagmask="0x80" />
              </param>
            </cmd></cmd_class>
            """;

        // Act
        var parameter = Assert.IsType<StructByteParameter>(Read(xml).Single().Commands.Single().Parameters.Single());

        // Assert
        var meterType = parameter.Fields.Single(field => field.XmlName == "Meter Type");
        var rateType = parameter.Fields.Single(field => field.XmlName == "Rate Type");
        var scaleBit = parameter.Fields.Single(field => field.XmlName == "Scale Bit 2");
        Assert.Equal(expectedTypeVersion, meterType.MinimumVersion);
        Assert.Equal(2, rateType.MinimumVersion);
        Assert.Equal(2, scaleBit.MinimumVersion);
    }

    [Fact]
    public void WhenAFieldMovesToOtherBitsInALaterVersion_ThenTheCommandIsOpaque()
    {
        // Arrange
        const string xml = """
            <cmd_class key="0x70" version="1" name="COMMAND_CLASS_TEST"><cmd key="0x01" name="TEST_SET">
              <param key="0x00" name="Properties1" type="STRUCT_BYTE"><bitfield key="0x00" fieldname="Level" fieldmask="0x0F" /></param>
            </cmd></cmd_class>
            <cmd_class key="0x70" version="2" name="COMMAND_CLASS_TEST"><cmd key="0x01" name="TEST_SET">
              <param key="0x00" name="Properties1" type="STRUCT_BYTE"><bitfield key="0x00" fieldname="Level" fieldmask="0x1C" shifter="2" /></param>
            </cmd></cmd_class>
            """;

        // Act
        var command = Read(xml).Single().Commands.Single();

        // Assert
        Assert.Equal("The field 'Level' of 'Properties1' in version 1 does not fit the fields of version 2.", command.OpaqueReason);
    }

    [Fact]
    public void WhenASizeMaskIsWiderInAnOlderVersion_ThenTheCommandIsOpaque()
    {
        // Arrange
        const string xml = """
            <cmd_class key="0x70" version="1" name="COMMAND_CLASS_TEST"><cmd key="0x01" name="TEST_REPORT">
              <param key="0x00" name="Properties1" type="STRUCT_BYTE"><bitfield key="0x00" fieldname="Size" fieldmask="0x0F" /></param>
              <param key="0x01" name="Value" type="VARIANT"><variant paramoffs="0" sizemask="0x0F" /></param>
            </cmd></cmd_class>
            <cmd_class key="0x70" version="2" name="COMMAND_CLASS_TEST"><cmd key="0x01" name="TEST_REPORT">
              <param key="0x00" name="Properties1" type="STRUCT_BYTE"><bitfield key="0x00" fieldname="Size" fieldmask="0x07" /></param>
              <param key="0x01" name="Value" type="VARIANT"><variant paramoffs="0" sizemask="0x07" /></param>
            </cmd></cmd_class>
            """;

        // Act
        var command = Read(xml).Single().Commands.Single();

        // Assert
        Assert.Equal("The size mask of 'Value' in version 1 is not contained in the one of version 2.", command.OpaqueReason);
    }

    [Fact]
    public void WhenTheFieldsOfAStructByteOverlap_ThenReadingFails()
    {
        // Arrange
        const string xml = """
            <cmd_class key="0x70" version="1" name="COMMAND_CLASS_TEST"><cmd key="0x01" name="TEST_SET">
              <param key="0x00" name="Properties1" type="STRUCT_BYTE">
                <bitfield key="0x00" fieldname="Level" fieldmask="0x0F" />
                <bitflag key="0x01" flagname="Flag" flagmask="0x08" />
              </param>
            </cmd></cmd_class>
            """;

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Read(xml));
        Assert.Equal("The fields of 'Properties1' overlap.", exception.Message);
    }

    [Fact]
    public void WhenVariablesTakeTheirSizeFromAFieldOrTheRest_ThenTheSizesSayHow()
    {
        // Arrange
        const string xml = """
            <cmd_class key="0x56" version="1" name="COMMAND_CLASS_CRC_16_ENCAP"><cmd key="0x01" name="CRC_16_ENCAP">
              <param key="0x00" name="Properties" type="STRUCT_BYTE"><bitfield key="0x00" fieldname="Size" fieldmask="0x07" /></param>
              <param key="0x01" name="Value" type="VARIANT"><variant paramoffs="0" sizemask="0x07" /></param>
              <param key="0x02" name="Data" type="VARIANT"><variant paramoffs="255" sizemask="0x00" sizechange="-2" /></param>
              <param key="0x03" name="Checksum" type="WORD" />
            </cmd></cmd_class>
            """;

        // Act
        var parameters = Read(xml).Single().Commands.Single().Parameters;

        // Assert
        Assert.Equal(new ReferencedSize(0, 0x07, 0, 0), Assert.IsType<BytesParameter>(parameters[1]).Size);
        Assert.Equal(new RestSize(-2), Assert.IsType<BytesParameter>(parameters[2]).Size);
    }

    [Fact]
    public void WhenAGroupCountsFromAParameter_ThenItIsAGroupWithItsParameters()
    {
        // Arrange
        const string xml = """
            <cmd_class key="0x86" version="1" name="COMMAND_CLASS_VERSION"><cmd key="0x12" name="VERSION_REPORT">
              <param key="0x00" name="Number of firmware targets" type="BYTE" />
              <variant_group key="0x01" name="vg" paramOffs="0x00" sizemask="0xFF" sizeoffs="0x00">
                <param key="0x00" name="Firmware Version" type="BYTE" />
                <param key="0x01" name="Firmware Sub Version" type="BYTE" />
              </variant_group>
            </cmd></cmd_class>
            """;

        // Act
        var group = Assert.IsType<GroupParameter>(Read(xml).Single().Commands.Single().Parameters[1]);

        // Assert
        Assert.Equal(new ReferencedSize(0, 0xFF, 0, 0), group.Count);
        Assert.Equal(2, group.Parameters.Count);
    }

    [Theory]
    [InlineData("""<param key="0x00" name="Marker" type="MARKER" />""", "Parameter 'Marker' has the unsupported type MARKER.")]
    [InlineData("""<param key="0x00" name="A" type="BYTE" /><param key="0x01" name="B" type="BYTE" optionaloffs="0x00" optionalmask="0xFF" /><param key="0x02" name="C" type="BYTE" />""", "Required parameter 'C' follows an optional parameter.")]
    [InlineData("""<param key="0x00" name="A" type="BYTE" /><param key="0x01" name="B" type="BYTE" optionaloffs="0x00" optionalmask="0x01" />""", "The condition of 'B' has the mask 0x01, but an integer condition needs 0xFF.")]
    [InlineData("""<param key="0x00" name="Properties1" type="STRUCT_BYTE"><bitfield key="0x00" fieldname="Mode" fieldmask="0x03" /></param><param key="0x01" name="B" type="BYTE" optionaloffs="0x00" optionalmask="0x01" />""", "The condition of 'B' has the mask 0x01, which is no flag of 'Properties1'.")]
    [InlineData("""<param key="0x00" name="Reserved" type="BYTE" /><param key="0x01" name="B" type="BYTE" optionaloffs="0x00" optionalmask="0xFF" />""", "The condition of 'B' has the mask 0xFF, but 'Reserved' is reserved and stores no size.")]
    [InlineData("""<param key="0x00" name="Properties1" type="STRUCT_BYTE"><bitflag key="0x00" flagname="Reserved" flagmask="0x80" /></param><param key="0x01" name="B" type="BYTE" optionaloffs="0x00" optionalmask="0x80" />""", "The condition of 'B' has the mask 0x80, which is a reserved flag of 'Properties1'.")]
    [InlineData("""<param key="0x00" name="Properties1" type="STRUCT_BYTE"><bitflag key="0x00" flagname="Present" flagmask="0x80" /></param><param key="0x01" name="Reserved" type="BYTE" optionaloffs="0x00" optionalmask="0x80" />""", "The conditional parameter 'Reserved' has no member that says whether it is present.")]
    [InlineData("""<param key="0x00" name="Data" type="VARIANT"><variant paramoffs="255" sizemask="0x00" /></param><param key="0x01" name="After" type="BYTE" />""", "'Data' leaves 0 bytes for the parameters after it, which take 1.")]
    [InlineData("""<param key="0x00" name="Value" type="VARIANT"><variant paramoffs="1" sizemask="0x07" /></param><param key="0x01" name="Size" type="BYTE" />""", "The size of 'Value' references parameter 1, which does not precede it.")]
    [InlineData("""<param key="0x00" name="Length" type="WORD" /><param key="0x01" name="List" type="BITMASK"><bitmask key="0x00" paramoffs="0" lenmask="0xFFFF" /></param>""", "The size of 'List' has a size mask wider than a byte.")]
    [InlineData("""<param key="0x00" name="Length" type="BYTE" /><param key="0x01" name="List" type="BITMASK"><bitmask key="0x00" paramoffs="0" lenmask="0x00" /></param>""", "The size of 'List' has no mask.")]
    [InlineData("""<param key="0x00" name="Count" type="BYTE" /><variant_group key="0x01" name="vg" paramOffs="0x00" sizemask="0xFF" />""", "Group 'vg' has no parameters.")]
    [InlineData("""<variant_group key="0x00" name="vg" paramOffs="255" sizemask="0x00" />""", "Group 'vg' has no parameters.")]
    [InlineData("""<variant_group key="0x00" name="vg" paramOffs="255" sizemask="0x00"><param key="0x00" name="Data" type="VARIANT"><variant paramoffs="255" sizemask="0x00" /></param></variant_group>""", "An entry of group 'vg' may be empty, so it cannot repeat until the end of the payload.")]
    public void WhenALayoutCannotBeModeled_ThenTheCommandIsOpaqueWithTheReason(string parameters, string reason)
    {
        // Arrange
        var xml = $"""<cmd_class key="0x70" version="1" name="COMMAND_CLASS_TEST"><cmd key="0x01" name="TEST_SET">{parameters}</cmd></cmd_class>""";

        // Act
        var command = Read(xml).Single().Commands.Single();

        // Assert
        Assert.Equal(reason, command.OpaqueReason);
    }

    [Theory]
    [InlineData("Length")]
    [InlineData("Reserved")]
    public void WhenAConditionReferencesASizeField_ThenTheCommandIsModeled(string sizeFieldName)
    {
        // Arrange
        var xml = $"""
            <cmd_class key="0x70" version="1" name="COMMAND_CLASS_TEST"><cmd key="0x01" name="TEST_SET">
              <param key="0x00" name="{sizeFieldName}" type="BYTE" />
              <param key="0x01" name="Value" type="VARIANT"><variant paramoffs="0" sizemask="0xFF" /></param>
              <param key="0x02" name="B" type="BYTE" optionaloffs="0x00" optionalmask="0xFF" />
            </cmd></cmd_class>
            """;

        // Act
        var command = Read(xml).Single().Commands.Single();

        // Assert
        Assert.Null(command.OpaqueReason);
        Assert.Equal(new PresenceCondition(0, 0xFF), command.Parameters[2].Condition);
    }

    [Theory]
    [InlineData("""<param key="0x00" name="A" type="BYTE" /><param key="0x02" name="B" type="BYTE" />""", "Parameter 'B' has the key 2, but is at index 1 of 'TEST_SET'.")]
    [InlineData("""<param key="0x00" name="Count" type="BYTE" /><variant_group key="0x01" name="vg" paramOffs="0x00" sizemask="0xFF"><param key="0x01" name="A" type="BYTE" /></variant_group>""", "Parameter 'A' has the key 1, but is at index 0 of 'vg'.")]
    public void WhenAParameterKeyIsNotItsIndex_ThenReadingFails(string parameters, string message)
    {
        // Arrange
        var xml = $"""<cmd_class key="0x70" version="1" name="COMMAND_CLASS_TEST"><cmd key="0x01" name="TEST_SET">{parameters}</cmd></cmd_class>""";

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Read(xml));
        Assert.Equal(message, exception.Message);
    }

    [Fact]
    public void WhenAConditionalParameterOverrideMatches_ThenTheParameterGetsTheCondition()
    {
        // Act
        var parameter = Read(NotificationReport, CreateConditionalOverride("Sequence Number", "Properties1")).Single().Commands.Single().Parameters[1];

        // Assert
        Assert.Equal(new PresenceCondition(0, 0x80), parameter.Condition);
    }

    [Theory]
    [InlineData("Properties1", "0x40", "The conditional parameter override for COMMAND_CLASS_NOTIFICATION NOTIFICATION_REPORT 'Sequence Number' has the mask 0x40, which is no flag of 'Properties1'.")]
    [InlineData("Event", "0x80", "The conditional parameter override for COMMAND_CLASS_NOTIFICATION NOTIFICATION_REPORT 'Sequence Number' has the mask 0x80, but an integer condition needs 0xFF.")]
    [InlineData("Properties1", "0x20", "The conditional parameter override for COMMAND_CLASS_NOTIFICATION NOTIFICATION_REPORT 'Sequence Number' has the mask 0x20, which is a reserved flag of 'Properties1'.")]
    [InlineData("Reserved", "0xFF", "The conditional parameter override for COMMAND_CLASS_NOTIFICATION NOTIFICATION_REPORT 'Sequence Number' has the mask 0xFF, but 'Reserved' is reserved and stores no size.")]
    public void WhenNoMemberSetsTheMaskOfAConditionalParameterOverride_ThenReadingFails(string whenParameter, string mask, string message)
    {
        // Arrange
        const string xml = """
            <cmd_class key="0x71" version="1" name="COMMAND_CLASS_NOTIFICATION"><cmd key="0x05" name="NOTIFICATION_REPORT">
              <param key="0x00" name="Event" type="BYTE" />
              <param key="0x01" name="Properties1" type="STRUCT_BYTE"><bitfield key="0x00" fieldname="Length" fieldmask="0x1F" /><bitflag key="0x01" flagname="Reserved" flagmask="0x20" /><bitflag key="0x02" flagname="Sequence" flagmask="0x80" /></param>
              <param key="0x02" name="Reserved" type="BYTE" />
              <param key="0x03" name="Sequence Number" type="BYTE" />
            </cmd></cmd_class>
            """;

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Read(xml, CreateConditionalOverride("Sequence Number", whenParameter, mask)));
        Assert.Equal(message, exception.Message);
    }

    [Fact]
    public void WhenAConditionalParameterOverrideNamesAMissingParameter_ThenReadingFailsWithBothNames()
    {
        // Arrange
        var overrides = CreateConditionalOverride("Sequence Number", "Properties9");

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Read(NotificationReport, overrides));
        Assert.Equal("The conditional parameter override for COMMAND_CLASS_NOTIFICATION NOTIFICATION_REPORT names a parameter that does not exist: 'Sequence Number' when 'Properties9'.", exception.Message);
    }

    [Fact]
    public void WhenAConditionalParameterOverrideTargetsACommandMadeOpaqueByAnOverride_ThenReadingFails()
    {
        // Arrange
        var overrides = new ZWaveGeneratorOverrides
        {
            OpaqueCommands = [new OpaqueCommandOverride { CommandClass = "COMMAND_CLASS_NOTIFICATION", Command = "NOTIFICATION_REPORT", Reason = "Test." }],
            ConditionalParameters = CreateConditionalOverride("Sequence Number", "Properties1").ConditionalParameters
        };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Read(NotificationReport, overrides));
        Assert.Equal("The conditional parameter override for COMMAND_CLASS_NOTIFICATION NOTIFICATION_REPORT 'Sequence Number' applies to an opaque command: Test.", exception.Message);
    }

    [Fact]
    public void WhenAConditionalParameterOverrideTargetsACommandWithAnUnsupportedLayout_ThenReadingFails()
    {
        // Arrange
        const string xml = """
            <cmd_class key="0x71" version="1" name="COMMAND_CLASS_NOTIFICATION"><cmd key="0x05" name="NOTIFICATION_REPORT">
              <param key="0x00" name="Properties1" type="STRUCT_BYTE"><bitflag key="0x00" flagname="Sequence" flagmask="0x80" /></param>
              <param key="0x01" name="Sequence Number" type="BYTE" />
              <param key="0x02" name="Marker" type="MARKER" />
            </cmd></cmd_class>
            """;

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Read(xml, CreateConditionalOverride("Sequence Number", "Properties1")));
        Assert.Contains("applies to an opaque command: Parameter 'Marker' has the unsupported type MARKER.", exception.Message);
    }

    [Fact]
    public void WhenAConditionMakesTheLayoutInvalid_ThenReadingFails()
    {
        // Arrange
        const string xml = """
            <cmd_class key="0x71" version="1" name="COMMAND_CLASS_NOTIFICATION"><cmd key="0x05" name="NOTIFICATION_REPORT">
              <param key="0x00" name="Properties1" type="STRUCT_BYTE"><bitflag key="0x00" flagname="Sequence" flagmask="0x80" /></param>
              <param key="0x01" name="Sequence Number" type="BYTE" />
              <param key="0x02" name="Event" type="BYTE" />
            </cmd></cmd_class>
            """;

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Read(xml, CreateConditionalOverride("Sequence Number", "Properties1")));
        Assert.Contains("applies to an opaque command: Required parameter 'Event' follows an optional parameter.", exception.Message);
    }

    [Fact]
    public void WhenAnOverrideMatchesNothing_ThenReadingFails()
    {
        // Arrange
        var overrides = new ZWaveGeneratorOverrides { ExcludedCommandClasses = ["COMMAND_CLASS_DOES_NOT_EXIST"] };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Read(SwitchBinary, overrides));
        Assert.Contains("COMMAND_CLASS_DOES_NOT_EXIST", exception.Message);
    }

    [Fact]
    public void WhenAValueReportOverrideMatchesNothing_ThenReadingFails()
    {
        // Arrange
        var overrides = new ZWaveGeneratorOverrides
        {
            ValueReportExcludedCommandClasses = ["COMMAND_CLASS_DOES_NOT_EXIST"],
            ValueReportKeys = [new ValueReportKeysOverride { CommandClass = "COMMAND_CLASS_SWITCH_BINARY", Command = "SWITCH_BINARY_MISSING_REPORT", Keys = ["Current Value"] }],
            ValueReportExcludedCommands = [new ValueReportExcludedCommandOverride { CommandClass = "COMMAND_CLASS_SWITCH_BINARY", Command = "SWITCH_BINARY_OTHER_REPORT" }]
        };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Read(SwitchBinary, overrides));
        Assert.Equal("overrides.json has entries that match nothing in zwave.xml: COMMAND_CLASS_DOES_NOT_EXIST, COMMAND_CLASS_SWITCH_BINARY SWITCH_BINARY_MISSING_REPORT, COMMAND_CLASS_SWITCH_BINARY SWITCH_BINARY_OTHER_REPORT.", exception.Message);
    }

    [Fact]
    public void WhenANamedValuesOverrideNamesAByteParameter_ThenItHasTheValuesInEveryCommandAndGroupOfTheCommandClass()
    {
        // Arrange
        var overrides = CreateNamedValuesOverride("Component");

        // Act
        var commandClass = Read(ComponentCommandClass, overrides).Single();

        // Assert
        var expected = new[] { new NamedValue("First", 0), new NamedValue("Second", 1) };
        var get = commandClass.Commands.Single(command => command.XmlName == "TEST_GET");
        var set = commandClass.Commands.Single(command => command.XmlName == "TEST_SET");
        Assert.Equal(expected, Assert.IsType<IntegerParameter>(get.Parameters.Single()).Values);
        Assert.Equal(expected, Assert.IsType<IntegerParameter>(Assert.IsType<GroupParameter>(set.Parameters[1]).Parameters[0]).Values);
        Assert.Empty(Assert.IsType<IntegerParameter>(Assert.IsType<GroupParameter>(set.Parameters[1]).Parameters[1]).Values);
    }

    [Fact]
    public void WhenTwoNamedValuesOverridesNameParametersOfOneCommandClass_ThenEachParameterHasItsValues()
    {
        // Arrange
        var overrides = new ZWaveGeneratorOverrides
        {
            NamedValues =
            [
                new NamedValuesOverride { CommandClass = "COMMAND_CLASS_TEST", Parameter = "Component", Values = ["First", "Second"] },
                new NamedValuesOverride { CommandClass = "COMMAND_CLASS_TEST", Parameter = "Value", Values = ["Off", "On"] }
            ]
        };

        // Act
        var commandClass = Read(ComponentCommandClass, overrides).Single();

        // Assert
        var entry = Assert.IsType<GroupParameter>(commandClass.Commands.Single(command => command.XmlName == "TEST_SET").Parameters[1]).Parameters;
        Assert.Equal(["First", "Second"], Assert.IsType<IntegerParameter>(entry[0]).Values.Select(value => value.Name));
        Assert.Equal(["Off", "On"], Assert.IsType<IntegerParameter>(entry[1]).Values.Select(value => value.Name));
    }

    [Fact]
    public void WhenANamedValuesOverrideMatchesNoParameter_ThenReadingFails()
    {
        // Arrange
        var overrides = CreateNamedValuesOverride("Missing");

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Read(ComponentCommandClass, overrides));
        Assert.Equal("overrides.json has entries that match nothing in zwave.xml: COMMAND_CLASS_TEST 'Missing'.", exception.Message);
    }

    [Theory]
    [InlineData("""<param key="0x00" name="Component" type="WORD" />""")]
    [InlineData("""<param key="0x00" name="Component" type="CONST"><const key="0x00" flagname="Zero" flagmask="0x00" /></param>""")]
    public void WhenANamedValuesOverrideNamesAParameterThatIsNoByteOrHasNamedValues_ThenReadingFails(string parameter)
    {
        // Arrange
        var xml = $"""<cmd_class key="0xF0" version="1" name="COMMAND_CLASS_TEST"><cmd key="0x01" name="TEST_GET">{parameter}</cmd></cmd_class>""";

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Read(xml, CreateNamedValuesOverride("Component")));
        Assert.Contains("COMMAND_CLASS_TEST TEST_GET 'Component'", exception.Message);
    }

    [Fact]
    public void WhenReadingTheEmbeddedDefinitions_ThenTheColorComponentsOfColorSwitchHaveNames()
    {
        // Act
        var commandClass = ZWaveDefinitions.LoadCommandClasses().Single(candidate => candidate.XmlName == "COMMAND_CLASS_SWITCH_COLOR");

        // Assert
        var report = commandClass.Commands.Single(command => command.XmlName == "SWITCH_COLOR_REPORT");
        Assert.Equal(
            ["Warm White", "Cold White", "Red", "Green", "Blue", "Amber", "Cyan", "Purple", "Index"],
            Assert.IsType<IntegerParameter>(report.Parameters[0]).Values.Select(value => value.Name));
    }

    [Fact]
    public void WhenReadingTheEmbeddedDefinitions_ThenEveryCommandClassButTheProtocolIsRead()
    {
        // Act
        var commandClasses = ZWaveDefinitions.LoadCommandClasses();
        var meter = commandClasses.Single(commandClass => commandClass.XmlName == "COMMAND_CLASS_METER");

        // Assert
        Assert.Equal(138, commandClasses.Count);
        Assert.DoesNotContain(commandClasses, commandClass => commandClass.XmlName == "ZWAVE_CMD_CLASS");
        Assert.Equal(6, meter.LatestVersion);
        Assert.Equal(["METER_GET", "METER_REPORT", "METER_SUPPORTED_GET", "METER_SUPPORTED_REPORT", "METER_RESET"], meter.Commands.Select(command => command.XmlName));
        Assert.All(meter.Commands, command => Assert.False(command.IsOpaque));
    }

    private static ZWaveGeneratorOverrides CreateConditionalOverride(string parameter, string whenParameter, string mask = "0x80") => new()
    {
        ConditionalParameters = [new ConditionalParameterOverride { CommandClass = "COMMAND_CLASS_NOTIFICATION", Command = "NOTIFICATION_REPORT", Parameter = parameter, WhenParameter = whenParameter, Mask = mask }]
    };

    private static ZWaveGeneratorOverrides CreateNamedValuesOverride(string parameter) => new()
    {
        NamedValues = [new NamedValuesOverride { CommandClass = "COMMAND_CLASS_TEST", Parameter = parameter, Values = ["First", "Second"] }]
    };

    private static IReadOnlyList<CommandClassModel> Read(string commandClasses, ZWaveGeneratorOverrides? overrides = null)
        => ZWaveXmlReader.Read(XDocument.Parse($"<zw_classes>{commandClasses}</zw_classes>"), overrides ?? new ZWaveGeneratorOverrides());
}
