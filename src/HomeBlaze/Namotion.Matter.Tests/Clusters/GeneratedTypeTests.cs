using Namotion.Matter.Clusters;
using Namotion.Matter.Values;
using static Namotion.Matter.Tests.MatterJson;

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
        var deviceTypes = value.GetList(Descriptor.DeviceTypeStruct.Read);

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
    public void WhenWritingRequestWithPrimitiveList_ThenItemsAreWrittenInOrder()
    {
        // Act
        var json = Write(new Groups.GetGroupMembershipRequest { GroupList = [3, 1, 2] });

        // Assert
        Assert.Equal("""{"groupList":[3,1,2]}""", json);
    }

    [Fact]
    public void WhenStructHasEpochSeconds_ThenSecondsSinceTheMatterEpochAreWritten()
    {
        // Arrange
        var measurement = new ElectricalEnergyMeasurement.EnergyMeasurementStruct { Energy = 1500, StartTimestamp = new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero) };

        // Act
        var json = Write(measurement);

        // Assert
        Assert.Equal("""{"energy":1500,"startTimestamp":849182400}""", json);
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

    [Fact]
    public void WhenWritingOptionalNullableField_ThenAbsentNullAndValueDiffer()
    {
        // Act: the default duration, open indefinitely, and open for 60 seconds
        var absent = Write(new ValveConfigurationAndControl.OpenRequest { OpenDuration = Optional<TimeSpan?>.Absent });
        var indefinitely = Write(new ValveConfigurationAndControl.OpenRequest { OpenDuration = null });
        var duration = Write(new ValveConfigurationAndControl.OpenRequest { OpenDuration = TimeSpan.FromSeconds(60) });

        // Assert
        Assert.Equal("{}", absent);
        Assert.Equal("""{"openDuration":null}""", indefinitely);
        Assert.Equal("""{"openDuration":60}""", duration);
    }

    [Fact]
    public void WhenReadingOptionalNullableField_ThenAbsentAndNullDiffer()
    {
        // Act
        var absent = DoorLock.SetCredentialResponse.Read(Parse("""{"status":0,"userIndex":1}"""));
        var none = DoorLock.SetCredentialResponse.Read(Parse("""{"status":0,"userIndex":1,"nextCredentialIndex":null}"""));
        var next = DoorLock.SetCredentialResponse.Read(Parse("""{"status":0,"userIndex":1,"nextCredentialIndex":3}"""));

        // Assert
        Assert.False(absent.NextCredentialIndex.IsPresent);
        Assert.Equal(new Optional<ushort?>(null), none.NextCredentialIndex);
        Assert.Equal(new Optional<ushort?>(3), next.NextCredentialIndex);
    }

    [Fact]
    public void WhenMandatoryNullableFieldIsMissing_ThenItIsReadAsNull()
    {
        // Act
        var response = DoorLock.SetCredentialResponse.Read(Parse("""{"status":0}"""));

        // Assert
        Assert.Null(response.UserIndex);
    }

    [Fact]
    public void WhenFieldIsLocalTime_ThenWallClockSecondsAreWrittenAndReadWithoutTimeZone()
    {
        // Arrange
        var request = new DoorLock.SetYearDayScheduleRequest
        {
            YearDayIndex = 1,
            UserIndex = 2,
            LocalStartTime = new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Unspecified),
            LocalEndTime = new DateTime(2026, 11, 28, 13, 0, 0, DateTimeKind.Unspecified)
        };

        // Act
        var json = Write(request);
        var response = DoorLock.GetYearDayScheduleResponse.Read(Parse("""{"yearDayIndex":1,"userIndex":2,"status":0,"localStartTime":849182400,"localEndTime":849186000}"""));

        // Assert
        Assert.Equal("""{"yearDayIndex":1,"userIndex":2,"localStartTime":849182400,"localEndTime":849186000}""", json);
        Assert.Equal(new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Unspecified), response.LocalStartTime);
        Assert.Equal(DateTimeKind.Unspecified, response.LocalStartTime!.Value.Kind);
    }

    [Fact]
    public void WhenReadingTagKeyedAttributeStructWithOptionalField_ThenAbsentNullAndValueDiffer()
    {
        // Arrange: entries of attribute Thermostat Presets as matterjs-server sends them, keyed by tag
        var value = Parse("""[{"0":"AQ==","1":1,"5":true},{"0":"Ag==","1":2,"2":null,"5":false},{"0":"Aw==","1":3,"2":"Night","5":false}]""");

        // Act
        var presets = value.GetList(Thermostat.PresetStruct.Read);

        // Assert
        Assert.Equal([Optional<string?>.Absent, new Optional<string?>(null), new Optional<string?>("Night")], presets.Select(preset => preset.Name));
        Assert.Equal([true, false, false], presets.Select(preset => preset.BuiltIn));
    }

    [Fact]
    public void WhenStructWithOptionalFieldIsWrittenAndReadBack_ThenAbsentNullAndValueAreKept()
    {
        // Arrange
        var tags = new[] { Optional<string?>.Absent, new Optional<string?>(null), new Optional<string?>("Kitchen") }
            .Select(label => new Globals.SemanticTagStruct { MfgCode = null, NamespaceId = 7, Tag = 1, Label = label })
            .ToArray();

        // Act
        var json = tags.Select(tag => Write(tag)).ToArray();
        var read = json.Select(text => Globals.SemanticTagStruct.Read(Parse(text)).Label).ToArray();

        // Assert
        Assert.Equal(
            ["""{"mfgCode":null,"namespaceId":7,"tag":1}""", """{"mfgCode":null,"namespaceId":7,"tag":1,"label":null}""", """{"mfgCode":null,"namespaceId":7,"tag":1,"label":"Kitchen"}"""],
            json);
        Assert.Equal(tags.Select(tag => tag.Label), read);
    }

    [Fact]
    public void WhenBitmapValueDoesNotFitItsType_ThenReadingThrowsFormatException()
    {
        // Arrange: AlarmBitmap is a map32, generated as uint
        var value = Parse("""{"active":4294967296,"inactive":0,"state":0,"mask":0}""");

        // Act & Assert
        Assert.Throws<FormatException>(() => DishwasherAlarm.NotifyEvent.Read(value));
    }

    [Fact]
    public void WhenLocalTimeIsNotOfUnspecifiedKind_ThenWritingThrowsArgumentException()
    {
        // Arrange
        var request = new DoorLock.SetYearDayScheduleRequest
        {
            YearDayIndex = 1,
            UserIndex = 2,
            LocalStartTime = new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Local),
            LocalEndTime = new DateTime(2026, 11, 28, 13, 0, 0, DateTimeKind.Unspecified)
        };

        // Act & Assert
        Assert.Throws<ArgumentException>(() => Write(request));
    }

    [Fact]
    public void WhenFieldIsElapsedSeconds_ThenWholeSecondsAreWrittenAndOthersThrow()
    {
        // Act
        var json = Write(new ValveConfigurationAndControl.OpenRequest { OpenDuration = TimeSpan.FromMinutes(2) });

        // Assert
        Assert.Equal("""{"openDuration":120}""", json);
        Assert.Throws<ArgumentException>(() => Write(new ValveConfigurationAndControl.OpenRequest { OpenDuration = TimeSpan.FromMilliseconds(1500) }));
        Assert.Throws<ArgumentOutOfRangeException>(() => Write(new ValveConfigurationAndControl.OpenRequest { OpenDuration = TimeSpan.FromSeconds(-1) }));
        Assert.Throws<ArgumentOutOfRangeException>(() => Write(new ValveConfigurationAndControl.OpenRequest { OpenDuration = TimeSpan.FromSeconds(uint.MaxValue + 1L) }));
    }

    [Fact]
    public void WhenTimePointIsBeforeTheMatterEpoch_ThenWritingThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var measurement = new ElectricalEnergyMeasurement.EnergyMeasurementStruct { Energy = 1500, StartTimestamp = new DateTimeOffset(1999, 12, 31, 23, 59, 59, TimeSpan.Zero) };

        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => Write(measurement));
    }

    [Fact]
    public void WhenSecondsFieldKeepsANarrowIntegerType_ThenWritingAboveItsRangeThrows()
    {
        // Act
        var json = Write(new DoorLock.UnlockWithTimeoutRequest { Timeout = TimeSpan.FromMinutes(5) });

        // Assert: Timeout is a uint16 count of seconds
        Assert.Equal("""{"timeout":300}""", json);
        Assert.Throws<ArgumentOutOfRangeException>(() => Write(new DoorLock.UnlockWithTimeoutRequest { Timeout = TimeSpan.FromSeconds(ushort.MaxValue + 1) }));
    }

    [Fact]
    public void WhenOffsetFieldIsNegative_ThenSignedSecondsAreWrittenAndRead()
    {
        // Arrange
        var timeZone = new TimeSynchronization.TimeZoneStruct { Offset = TimeSpan.FromHours(-5), ValidAt = new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero) };

        // Act
        var json = Write(timeZone);
        var read = TimeSynchronization.TimeZoneStruct.Read(Parse(json));

        // Assert
        Assert.Equal("""{"offset":-18000,"validAt":849182400000000}""", json);
        Assert.Equal(TimeSpan.FromHours(-5), read.Offset);
    }

    [Fact]
    public void WhenSecondsValueDoesNotFitItsIntegerType_ThenReadingThrowsFormatException()
    {
        // Arrange: Age of a route table entry is a uint8 count of seconds
        const string entry = """{"0":1,"1":2,"2":3,"3":4,"4":5,"5":6,"6":7,"7":{0},"8":true,"9":true}""";

        // Act
        var age = ThreadNetworkDiagnostics.RouteTableStruct.Read(Parse(entry.Replace("{0}", "255", StringComparison.Ordinal))).Age;

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(255), age);
        Assert.Throws<FormatException>(() => ThreadNetworkDiagnostics.RouteTableStruct.Read(Parse(entry.Replace("{0}", "256", StringComparison.Ordinal))));
    }
}
