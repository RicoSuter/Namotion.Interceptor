using System.Buffers;
using System.Text;
using System.Text.Json;
using Namotion.Matter.Clusters;
using Namotion.Matter.Server;

namespace Namotion.Matter.Tests.Clusters;

/// <summary>Reads values shaped like matterjs-server's JSON and writes payloads to it.</summary>
public class GeneratedTypeTests
{
    [Fact]
    public void WhenReadingAttributeStructList_ThenFieldsAreReadByTag()
    {
        // Arrange: attribute 0/29/0 (Descriptor DeviceTypeList) of a matterjs-server node dump
        var value = Parse("""[{"0":22,"1":4},{"0":14,"1":2}]""");

        // Act
        var deviceTypes = value.GetList(static item => Descriptor.DeviceTypeStruct.Read(item));

        // Assert
        Assert.Equal([(22u, (ushort)4), (14u, (ushort)2)], deviceTypes.Select(deviceType => (deviceType.DeviceType, deviceType.Revision)));
    }

    [Fact]
    public void WhenReadingStructWithOptionalFields_ThenPresentFieldsAreSetAndAbsentOnesAreNull()
    {
        // Arrange: attribute 0/40/19 (BasicInformation CapabilityMinima) without the two last optional fields
        var value = Parse("""{"0":3,"1":3,"2":20,"3":20}""");

        // Act
        var minima = BasicInformation.CapabilityMinimaStruct.Read(value);

        // Assert
        Assert.Equal((ushort)3, minima.CaseSessionsPerFabric);
        Assert.Equal((ushort)20, minima.SimultaneousWritesSupported);
        Assert.Null(minima.ReadPathsSupported);
        Assert.Null(minima.SubscribePathsSupported);
    }

    [Fact]
    public void WhenReadingEventData_ThenFieldsAreReadByName()
    {
        // Arrange: node_event data of a Switch MultiPressComplete event
        var value = Parse("""{"previousPosition":1,"totalNumberOfPressesCounted":2}""");

        // Act
        var pressed = Switch.MultiPressCompleteEvent.Read(value);

        // Assert
        Assert.Equal((byte)1, pressed.PreviousPosition);
        Assert.Equal((byte)2, pressed.TotalNumberOfPressesCounted);
    }

    [Fact]
    public void WhenMandatoryFieldIsMissing_ThenReadingThrowsFormatException()
    {
        // Arrange
        var value = Parse("""{"1":4}""");

        // Act & Assert
        var exception = Assert.Throws<FormatException>(() => Descriptor.DeviceTypeStruct.Read(value));
        Assert.Contains("'deviceType' (tag 0)", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenReadingEnumWithUnknownValue_ThenValueIsKept()
    {
        // Arrange
        var value = Parse("""{"0":7}""");

        // Act
        var state = OperationalState.OperationalStateStruct.Read(value);

        // Assert
        Assert.Equal((OperationalState.OperationalStateEnum)7, state.OperationalStateId);
        Assert.Null(state.OperationalStateLabel);
    }

    [Fact]
    public void WhenWritingRequestWithNullableField_ThenNullIsWrittenByName()
    {
        // Arrange
        var request = new LevelControl.MoveToLevelRequest { Level = 128, TransitionTime = null, OptionsMask = 0, OptionsOverride = LevelControl.OptionsBitmap.ExecuteIfOff };

        // Act
        var json = Write(request);

        // Assert
        Assert.Equal("""{"level":128,"transitionTime":null,"optionsMask":0,"optionsOverride":1}""", json);
    }

    [Fact]
    public void WhenWritingRequestWithUnsetOptionalField_ThenFieldIsLeftOut()
    {
        // Act
        var withoutPin = Write(new DoorLock.UnlockDoorRequest());
        var withPin = Write(new DoorLock.UnlockDoorRequest { PinCode = [1, 2, 3] });

        // Assert
        Assert.Equal("{}", withoutPin);
        Assert.Equal("""{"pinCode":"AQID"}""", withPin);
    }

    [Fact]
    public void WhenCommandAndResponseShareAnId_ThenRequestIsWrittenAndResponseIsRead()
    {
        // Arrange: Groups AddGroup and AddGroupResponse both have command ID 0
        var request = new Groups.AddGroupRequest { GroupId = 7, GroupName = "Kitchen" };

        // Act
        var json = Write(request);
        var response = Groups.AddGroupResponse.Read(Parse("""{"status":0,"groupId":7}"""));

        // Assert
        Assert.Equal((Groups.Commands.AddGroup, Groups.Commands.AddGroupResponse), (0u, 0u));
        Assert.Equal("""{"groupId":7,"groupName":"Kitchen"}""", json);
        Assert.Equal(((byte)0, (ushort)7), (response.Status, response.GroupId));
    }

    [Fact]
    public void WhenStructWithListIsWrittenAndReadBack_ThenItIsEqual()
    {
        // Arrange
        var option = new RvcCleanMode.ModeOptionStruct
        {
            Label = "Normal",
            Mode = 1,
            ModeTags = [new RvcCleanMode.ModeTagStruct { Value = RvcCleanMode.ModeTag.DeepClean }, new RvcCleanMode.ModeTagStruct { MfgCode = 0xFFF1, Value = (RvcCleanMode.ModeTag)0x8000 }]
        };

        // Act
        var json = Write(option);
        var read = RvcCleanMode.ModeOptionStruct.Read(Parse(json));

        // Assert
        Assert.Equal("""{"label":"Normal","mode":1,"modeTags":[{"value":16384},{"mfgCode":65521,"value":32768}]}""", json);
        Assert.Equal(("Normal", (byte)1), (read.Label, read.Mode));
        Assert.Equal([((ushort?)null, RvcCleanMode.ModeTag.DeepClean), ((ushort?)0xFFF1, (RvcCleanMode.ModeTag)0x8000)], read.ModeTags.Select(tag => (tag.MfgCode, tag.Value)));
    }

    [Fact]
    public void WhenStructHasEpochSeconds_ThenUnixSecondsAreReadAndWritten()
    {
        // Arrange: matterjs-server converts epoch-s values to Unix seconds
        var start = new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);

        // Act
        var json = Write(new ElectricalEnergyMeasurement.EnergyMeasurementStruct { Energy = 1500, StartTimestamp = start });
        var read = ElectricalEnergyMeasurement.EnergyMeasurementStruct.Read(Parse(json));

        // Assert
        Assert.Equal($$"""{"energy":1500,"startTimestamp":{{start.ToUnixTimeSeconds()}}}""", json);
        Assert.Equal(start, read.StartTimestamp);
        Assert.Null(read.EndTimestamp);
    }

    [Fact]
    public void WhenFabricScopedStructIsWrittenWithoutFabricIndex_ThenFieldIsLeftOut()
    {
        // Arrange
        var target = new Binding.TargetStruct { Node = 5, Endpoint = 1, Cluster = OnOff.Id };

        // Act
        var json = Write(target);

        // Assert
        Assert.Equal("""{"node":5,"endpoint":1,"cluster":6}""", json);
    }

    private static MatterValue Parse(string json) => new(JsonDocument.Parse(json).RootElement.Clone());

    private static string Write(IMatterPayload payload)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var jsonWriter = new Utf8JsonWriter(buffer))
        {
            payload.Write(new JsonMatterValueWriter(jsonWriter));
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
