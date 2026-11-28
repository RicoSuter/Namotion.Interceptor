extern alias ZWaveGenerator;

using ZWaveGenerator::Namotion.ZWave.Generator.Model;
using ZWaveGenerator::Namotion.ZWave.Generator.Planning;

namespace Namotion.ZWave.Tests.Generator;

public class CommandPlannerTests
{
    private static readonly IReadOnlyList<CommandClassPlan> Plans = CommandPlanner.Plan(ZWaveDefinitions.LoadCommandClasses());

    [Fact]
    public void WhenPlanningTheMeterReport_ThenSizeFieldsAreHiddenAndLaterParametersNullable()
    {
        // Act
        var scope = GetScope("MeterReport");

        // Assert
        Assert.Equal(
        [
            "MeterType MeterType", "MeterReportRateType RateType", "bool ScaleBit2", "byte ScaleBits10", "byte Precision",
            "ReadOnlyMemory<byte> MeterValue", "ushort? DeltaTime", "ReadOnlyMemory<byte>? PreviousMeterValue", "byte? Scale2"
        ], scope.Members.Select(member => $"{member.DeclaredType} {member.Name}"));
    }

    [Fact]
    public void WhenPlanningTheNotificationReport_ThenReservedParametersAreHiddenAndTheSequenceNumberIsConditional()
    {
        // Act
        var scope = GetScope("NotificationReport");
        var sequenceNumber = scope.Members.Single(member => member.Name == "SequenceNumber");

        // Assert
        Assert.Equal(
        [
            "V1AlarmType", "V1AlarmLevel", "NotificationStatus", "NotificationType", "Event", "Sequence", "EventParameter", "SequenceNumber"
        ], scope.Members.Select(member => member.Name));
        Assert.Equal("byte?", sequenceNumber.DeclaredType);
        Assert.Contains("Present only when", sequenceNumber.Summary);
    }

    [Theory]
    [InlineData("MeterGet", "Scale", "Scale. Available from version 2. At most 3 before version 3.")]
    [InlineData("SwitchMultilevelStartLevelChange", "IncDec", "Inc Dec. Available from version 3.")]
    [InlineData("ChimneyFanStatusReport", "Service", "Service (Alarm Status).")]
    public void WhenPlanningAFieldSummary_ThenAGenericParameterNameIsLeftOut(string typeName, string memberName, string summary)
    {
        // Act
        var member = GetScope(typeName).Members.Single(candidate => candidate.Name == memberName);

        // Assert
        Assert.Equal(summary, member.Summary);
    }

    [Fact]
    public void WhenAFieldHasDifferentValuesInTwoCommands_ThenEachEnumIsNamedAfterItsCommand()
    {
        // Act
        var meter = Plans.Single(plan => plan.Name == "Meter");

        // Assert
        Assert.Contains(meter.Enums, enumPlan => enumPlan.Name == "MeterType");
        Assert.Contains(meter.Enums, enumPlan => enumPlan.Name == "MeterReportRateType");
        Assert.Contains(meter.Enums, enumPlan => enumPlan.Name == "MeterSupportedReportRateType");
    }

    [Fact]
    public void WhenPlanningEnums_ThenReservedValuesAreLeftOutAndNamesCleaned()
    {
        // Act
        var status = Plans.Single(plan => plan.Name == "Supervision").Enums.Single(enumPlan => enumPlan.Name == "SupervisionStatus");
        var type = Plans.Single(plan => plan.Name == "Notification").Enums.Single(enumPlan => enumPlan.Name == "NotificationType");

        // Assert
        Assert.Equal(["NoSupport=0", "Working=1", "Fail=2", "Busy=3", "Success=255"], status.Members.Select(member => $"{member.Name}={member.Value}"));
        Assert.DoesNotContain(type.Members, member => member.Name.StartsWith("Reserved", StringComparison.Ordinal));
        Assert.Contains(type.Members, member => member is { Name: "AccessControl", Value: 6 });
    }

    [Fact]
    public void WhenPlanningAGroup_ThenItGetsAnEntryTypeAndItsCountFieldIsHidden()
    {
        // Act
        var scope = GetScope("VersionReport");
        var entries = scope.Members.Single(member => member.Name == "Entries");

        // Assert
        Assert.Equal("ImmutableArray<VersionReportEntry>?", entries.DeclaredType);
        Assert.DoesNotContain(scope.Members, member => member.Name == "NumberOfFirmwareTargets");
        Assert.Equal(["FirmwareVersion", "FirmwareSubVersion"], scope.Groups.Values.Single().Members.Select(member => member.Name));
    }

    [Fact]
    public void WhenAParameterReferencesACommandClass_ThenItsTypeIsTheCommandClassId()
    {
        // Act
        var scope = GetScope("MultiChannelCmdEncap");

        // Assert
        Assert.Equal(
        [
            "byte SourceEndPoint", "byte DestinationEndPoint", "bool BitAddress", "ZWaveCommandClassId EncapsulatedCommandClass", "byte EncapsulatedCommand", "ReadOnlyMemory<byte> Parameter"
        ], scope.Members.Select(member => $"{member.DeclaredType} {member.Name}"));
    }

    [Theory]
    [InlineData("Crc16Encap", "ZWaveCommandClassId EncapsulatedCommandClass", "byte EncapsulatedCommand")]
    [InlineData("MultiChannelMultiInstanceCmdEncap", "ZWaveCommandClassId EncapsulatedCommandClass", "byte EncapsulatedCommand")]
    [InlineData("MultiChannelCapabilityReport", "ReadOnlyMemory<byte> CommandClassList", null)]
    [InlineData("MultiChannelMultiInstanceGet", "ZWaveCommandClassId CommandClassValue", null)]
    [InlineData("VersionCapabilitiesReport", "bool CommandClassValue", null)]
    [InlineData("AssociationGrpInfoAssociationGroupCommandListReport", null, "ReadOnlyMemory<byte> CommandValue")]
    public void WhenAMemberWouldBeNamedLikeTheCommandIdentity_ThenItIsRenamedByWhatItReferences(string typeName, string? commandClass, string? command)
    {
        // Act
        var members = GetScope(typeName).Members.Select(member => $"{member.DeclaredType} {member.Name}").ToList();

        // Assert
        Assert.DoesNotContain(members, member => member.EndsWith(" CommandClass", StringComparison.Ordinal) || member.EndsWith(" Command", StringComparison.Ordinal));
        if (commandClass is not null)
        {
            Assert.Contains(commandClass, members);
        }

        if (command is not null)
        {
            Assert.Contains(command, members);
        }
    }

    [Fact]
    public void WhenPlanningTheMultiCommandEntry_ThenItsCommandReferencesAreNamedEncapsulated()
    {
        // Act
        var entry = GetScope("MultiCmdEncap").Groups.Values.Single();

        // Assert
        Assert.Equal(["EncapsulatedCommandClass", "EncapsulatedCommand", "Data"], entry.Members.Select(member => member.Name));
    }

    [Theory]
    [InlineData("SupervisionGet")]
    [InlineData("WakeOnCriticalMessageNotify")]
    public void WhenAParameterHoldsAWholeEncapsulatedCommand_ThenItIsNamedEncapsulatedCommandBytes(string typeName)
    {
        // Act
        var members = GetScope(typeName).Members.Select(member => $"{member.DeclaredType} {member.Name}").ToList();

        // Assert
        Assert.Contains("ReadOnlyMemory<byte> EncapsulatedCommandBytes", members);
        Assert.DoesNotContain(members, member => member.EndsWith(" EncapsulatedCommand", StringComparison.Ordinal) || member.EndsWith(" EncapsulatedPayload", StringComparison.Ordinal));
    }

    [Fact]
    public void WhenAnEnumWouldBeNamedLikeARecord_ThenItGetsTheValueSuffix()
    {
        // Arrange
        var status = new IntegerParameter(0, "Status", 1, [new NamedValue("Ok", 0), new NamedValue("Failed", 1)]);
        var commandClass = new CommandClassModel(0xF0, "COMMAND_CLASS_TEST", "Test", 1,
        [
            new CommandModel(0x01, "TEST_SET", "Test Set", 1, [status], null),
            new CommandModel(0x02, "TEST_STATUS", "Test Status", 1, [], null)
        ]);

        // Act
        var plan = CommandPlanner.Plan([commandClass]).Single();

        // Assert
        Assert.Equal("TestStatusValue", plan.Enums.Single().Name);
        Assert.Equal("TestStatusValue", plan.Commands[0].Scope!.Members.Single().TypeName);
    }

    [Fact]
    public void WhenAnOpaqueCommandIsPlanned_ThenItHasNoScope()
    {
        // Act
        var command = Plans.Single(plan => plan.Name == "CentralScene").Commands.Single(plan => plan.TypeName == "CentralSceneSupportedReport");

        // Assert
        Assert.Null(command.Scope);
    }

    private static ScopePlan GetScope(string typeName)
        => Plans.SelectMany(plan => plan.Commands).Single(command => command.TypeName == typeName).Scope!;
}
