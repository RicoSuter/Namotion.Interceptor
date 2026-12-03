extern alias ZWaveGenerator;

using System.Xml.Linq;
using ZWaveGenerator::Namotion.ZWave.Generator;
using ZWaveGenerator::Namotion.ZWave.Generator.Model;
using ZWaveGenerator::Namotion.ZWave.Generator.Planning;

namespace Namotion.ZWave.Tests.Generator;

public class ValueReportPlannerTests
{
    private static readonly IReadOnlyList<CommandClassPlan> Plans = ValueReportPlanner.Apply(CommandPlanner.Plan(ZWaveDefinitions.LoadCommandClasses()));

    private const string TestCommandClass = """
        <cmd_class key="0xF0" version="1" name="COMMAND_CLASS_TEST" help="Command Class Test">
          <cmd key="0x02" name="TEST_GET" help="Test Get"><param key="0x00" name="Type" type="BYTE" /></cmd>
          <cmd key="0x03" name="TEST_REPORT" help="Test Report">
            <param key="0x00" name="Type" type="BYTE" />
            <param key="0x01" name="Level" type="BYTE" />
          </cmd>
        </cmd_class>
        """;

    [Fact]
    public void WhenAReportSharesAFieldWithItsGet_ThenThatFieldIsAKey()
    {
        // Act
        var plan = GetValueReport("ThermostatSetpointReport");

        // Assert
        Assert.Equal("ThermostatSetpoint", plan.Id);
        Assert.Equal("Thermostat Setpoint", plan.Label);
        Assert.Equal(["Setpoint Type"], plan.Values.Where(value => value.IsKey).Select(value => value.Label));
        Assert.Null(plan.ParameterlessGet);
    }

    [Fact]
    public void WhenAReportHasAPrecisionScaleSizeAndValue_ThenTheyBecomeOneDecimal()
    {
        // Act
        var plan = GetValueReport("ThermostatSetpointReport");
        var value = plan.Values.Single(candidate => candidate.Kind == ReportValueKind.Decimal);

        // Assert
        Assert.Equal(["Setpoint Type", "Value"], plan.Values.Select(candidate => candidate.Label));
        Assert.Equal("Precision", value.Precision!.Name);
        Assert.Equal("Scale", value.ScaleExpression);
        Assert.True(plan.HasUnitTable);
    }

    [Fact]
    public void WhenAReportHasTwoDecimals_ThenEachHasItsOwnPrecisionAndScale()
    {
        // Act
        var plan = GetValueReport("IrrigationSystemStatusReport");
        var decimals = plan.Values.Where(value => value.Kind == ReportValueKind.Decimal).ToList();

        // Assert
        Assert.Equal(["Flow Value", "Pressure Value"], decimals.Select(value => value.Label));
        Assert.Equal(["FlowPrecision", "PressurePrecision"], decimals.Select(value => value.Precision!.Name));
        Assert.Equal(["FlowScale", "PressureScale"], decimals.Select(value => value.ScaleExpression));
        Assert.False(plan.HasUnitTable);
        Assert.DoesNotContain(plan.Values, value => value.Label.Contains("Size", StringComparison.Ordinal) || value.Label.Contains("Precision", StringComparison.Ordinal));
    }

    [Fact]
    public void WhenAValueBlockTakesTheRestOfTheReport_ThenItIsADecimalSlicedToItsSizeFieldWhichIsNoValue()
    {
        // Act
        var plan = GetValueReport("HrvStatusReport");
        var value = plan.Values.Single(candidate => candidate.Kind == ReportValueKind.Decimal);

        // Assert
        Assert.Equal(["Status Parameter", "Value"], plan.Values.Select(candidate => candidate.Label));
        Assert.Equal("Precision", value.Precision!.Name);
        Assert.Equal("Size", value.Size!.Name);
        Assert.Equal("Scale", value.ScaleExpression);
    }

    [Fact]
    public void WhenTheHelpOfAReportHasTwoSpacesBeforeReport_ThenItsLabelEndsWithoutASpace()
    {
        // Act
        var plan = GetValueReport("HrvControlVentilationRateReport");

        // Assert
        Assert.Equal("Hrv Control Ventilation Rate", plan.Label);
    }

    [Fact]
    public void WhenAFieldIsNamedNotUsed_ThenItIsNoValue()
    {
        // Act
        var plan = GetValueReport("ChimneyFanStatusReport");

        // Assert
        Assert.DoesNotContain(plan.Values, value => value.Label == "Not Used");
        Assert.Contains(plan.Values, value => value.Label == "Speed change Enable");
    }

    [Theory]
    [InlineData("SwitchMultilevelReport", "Target Value")]
    [InlineData("SwitchColorReport", "Target Value")]
    [InlineData("DoorLockOperationReport", "Target Door Lock Mode")]
    public void WhenAReportHasADurationField_ThenItIsNoValue(string typeName, string otherValue)
    {
        // Act
        var plan = GetValueReport(typeName);

        // Assert
        Assert.DoesNotContain(plan.Values, value => value.Label == "Duration");
        Assert.Contains(plan.Values, value => value.Label == otherValue);
    }

    [Fact]
    public void WhenAReportIsLeftOutByTheOverrides_ThenItHasNoValuesAndTheOtherReportsOfItsCommandClassKeepTheirs()
    {
        // Arrange
        const string commandClass = """
            <cmd_class key="0xF0" version="1" name="COMMAND_CLASS_TEST" help="Command Class Test">
              <cmd key="0x02" name="TEST_GET" help="Test Get" />
              <cmd key="0x03" name="TEST_REPORT" help="Test Report"><param key="0x00" name="Level" type="BYTE" /></cmd>
              <cmd key="0x04" name="TEST_OTHER_GET" help="Test Other Get" />
              <cmd key="0x05" name="TEST_OTHER_REPORT" help="Test Other Report"><param key="0x00" name="Level" type="BYTE" /></cmd>
            </cmd_class>
            """;
        var overrides = new ZWaveGeneratorOverrides { ValueReportExcludedCommands = [new ValueReportExcludedCommandOverride { CommandClass = "COMMAND_CLASS_TEST", Command = "TEST_OTHER_REPORT" }] };

        // Act
        var commands = Plan(commandClass, overrides).Single().Commands;

        // Assert
        Assert.NotNull(commands.Single(command => command.Model.XmlName == "TEST_REPORT").ValueReport);
        Assert.Null(commands.Single(command => command.Model.XmlName == "TEST_OTHER_REPORT").ValueReport);
    }

    [Fact]
    public void WhenAReportNameAndHelpStartWithCommandClass_ThenOverridesNameItsKeysAndItsLabelLacksThePrefix()
    {
        // Act
        var plan = GetValueReport("SecurityPanelZoneSensorCommandClassSecurityPanelZoneSensorInstalledReport");

        // Assert
        Assert.Equal("Security Panel Zone Sensor Installed", plan.Label);
        Assert.Equal(["Zone number"], plan.Values.Where(value => value.IsKey).Select(value => value.Label));
        Assert.Contains(plan.Values, value => value is { Label: "Number of Sensors", IsKey: false });
    }

    [Fact]
    public void WhenTheMeterReportIsPlanned_ThenItsTypesAreKeysItsScaleFieldsAreNoValuesAndItsScaleIsTheCombinedOne()
    {
        // Act
        var plan = GetValueReport("MeterReport");

        // Assert
        Assert.Equal(["Meter Type", "Rate Type", "Meter Value", "Delta Time", "Previous Meter Value"], plan.Values.Select(value => value.Label));
        Assert.Equal(["Meter Type", "Rate Type"], plan.Values.Where(value => value.IsKey).Select(value => value.Label));
        Assert.All(plan.Values.Where(value => value.Kind == ReportValueKind.Decimal), value => Assert.Equal("Scale", value.ScaleExpression));
    }

    [Theory]
    [InlineData("AssociationReport")]
    [InlineData("VersionReport")]
    [InlineData("ConfigurationReport")]
    [InlineData("WakeUpIntervalReport")]
    [InlineData("MeterTblMonitorMeterTblCurrentDataReport")]
    [InlineData("DcpMonitorDcpListReport")]
    [InlineData("ThermostatSetpointSupportedReport")]
    [InlineData("ThermostatSetpointCapabilitiesReport")]
    [InlineData("SensorMultilevelSupportedScaleReport")]
    [InlineData("MeterSupportedReport")]
    [InlineData("IrrigationValveTableReport")]
    [InlineData("IndicatorDescriptionReport")]
    [InlineData("AvRendererStatusReport")]
    [InlineData("ChimneyFanAlarmLogReport")]
    [InlineData("ThermostatOperatingStateLoggingReport")]
    [InlineData("DoorLockConfigurationReport")]
    [InlineData("IrrigationSystemConfigReport")]
    [InlineData("IrrigationValveConfigReport")]
    [InlineData("PrepaymentBalanceReport")]
    [InlineData("TariffTblMonitorTariffTblReport")]
    [InlineData("RateTblMonitorRateTblReport")]
    [InlineData("BasicTariffInfoReport")]
    [InlineData("ThermostatSetbackReport")]
    [InlineData("ProtectionEcReport")]
    [InlineData("ProtectionTimeoutReport")]
    public void WhenAReportIsLeftOutOrHasNoValueBesidesItsKeys_ThenItHasNoValues(string typeName)
    {
        // Act
        var command = GetCommand(typeName);

        // Assert
        Assert.Null(command.ValueReport);
    }

    [Fact]
    public void WhenAReportHasASizeFieldAndAByteBlock_ThenNeitherIsAValue()
    {
        // Act
        var plan = GetValueReport("ThermostatModeReport");

        // Assert
        Assert.Equal(["Mode"], plan.Values.Select(value => value.Label));
    }

    [Fact]
    public void WhenAReportHasAnEnumAndAGetWithoutMembers_ThenTheValueHasTheEnumAndTheGetIsParameterless()
    {
        // Act
        var plan = GetValueReport("ThermostatModeReport");

        // Assert
        Assert.Equal("ThermostatModeMode", plan.Values.Single().Labels?.EnumName);
        Assert.Equal("ThermostatModeGet", plan.ParameterlessGet?.TypeName);
    }

    [Theory]
    [InlineData("ThermostatModeReport", "Mode", "ReservedA", "Heat")]
    [InlineData("ThermostatSetpointReport", "Setpoint Type", "NotSupported1", "Heating1")]
    [InlineData("MeterReport", "Rate Type", "NotToBeUsed", "Import")]
    public void WhenAnEnumValueIsAPlaceholder_ThenItHasNoLabelButStaysInTheEnum(string typeName, string valueName, string placeholder, string labeled)
    {
        // Act
        var labels = GetValueReport(typeName).Values.Single(value => value.Label == valueName).Labels!;

        // Assert
        var enumPlan = Plans.SelectMany(plan => plan.Enums).Single(candidate => candidate.Name == labels.EnumName);
        Assert.Contains(enumPlan.Members, member => member.Name == placeholder);
        Assert.DoesNotContain(labels.Members, member => member.Name == placeholder);
        Assert.Contains(labels.Members, member => member.Name == labeled);
    }

    [Fact]
    public void WhenTheEnumOfAKeyHasNotSupportedValues_ThenTheyEmptyTheReport()
    {
        // Act
        var labels = GetValueReport("ThermostatSetpointReport").Values.Single(value => value.IsKey).Labels!;

        // Assert
        Assert.Equal(["NotSupported", "NotSupported1", "NotSupported2", "NotSupported3", "NotSupported4"], labels.EmptyReportPlaceholders.Select(member => member.Name));
    }

    [Fact]
    public void WhenTheEnumOfAKeyHasAReservedGap_ThenTheGapEmptiesTheReport()
    {
        // Act
        var labels = GetValueReport("HumidityControlSetpointReport").Values.Single(value => value.IsKey).Labels!;

        // Assert
        Assert.Equal<byte>([0], labels.EmptyReportPlaceholderGaps);
        Assert.Empty(labels.EmptyReportPlaceholders);
    }

    [Fact]
    public void WhenAReservedValueFollowsTheHighestNamedValue_ThenItIsNoGap()
    {
        // Arrange
        const string xml = """
            <cmd_class key="0xF0" version="1" name="COMMAND_CLASS_TEST" help="Command Class Test">
              <cmd key="0x02" name="TEST_GET" help="Test Get">
                <param key="0x00" name="Properties1" type="STRUCT_BYTE">
                  <fieldenum key="0x00" fieldname="Type" fieldmask="0x0F"><fieldenum key="0x01" value="First" /><fieldenum value="Reserved" /></fieldenum>
                </param>
              </cmd>
              <cmd key="0x03" name="TEST_REPORT" help="Test Report">
                <param key="0x00" name="Properties1" type="STRUCT_BYTE">
                  <fieldenum key="0x00" fieldname="Type" fieldmask="0x0F"><fieldenum key="0x01" value="First" /><fieldenum value="Reserved" /></fieldenum>
                </param>
                <param key="0x01" name="Level" type="BYTE" />
              </cmd>
            </cmd_class>
            """;

        // Act
        var report = Plan(xml).Single().Commands.Single(command => command.Model.XmlName == "TEST_REPORT").ValueReport!;

        // Assert
        Assert.Equal<byte>([0], report.Values.Single(value => value.IsKey).Labels!.EmptyReportPlaceholderGaps);
    }

    [Fact]
    public void WhenTheEnumOfAKeyHasANotToBeUsedValue_ThenItHasNoLabelButDoesNotEmptyTheReport()
    {
        // Act
        var labels = GetValueReport("MeterReport").Values.Single(value => value.Label == "Rate Type").Labels!;

        // Assert
        Assert.DoesNotContain(labels.Members, member => member.Name == "NotToBeUsed");
        Assert.Empty(labels.EmptyReportPlaceholders);
        Assert.Empty(labels.EmptyReportPlaceholderGaps);
    }

    [Fact]
    public void WhenAReportHasReservedFieldsAndReportsToFollow_ThenTheyAreNoValues()
    {
        // Arrange
        const string xml = """
            <cmd_class key="0xF0" version="1" name="COMMAND_CLASS_TEST" help="Command Class Test">
              <cmd key="0x03" name="TEST_REPORT" help="Test Report">
                <param key="0x00" name="Reports to Follow" type="BYTE" />
                <param key="0x01" name="Reserved" type="BYTE" />
                <param key="0x02" name="Properties1" type="STRUCT_BYTE">
                  <bitfield key="0x00" fieldname="Level" fieldmask="0x0F" />
                  <bitfield key="0x01" fieldname="Reserved" fieldmask="0xF0" shifter="4" />
                </param>
              </cmd>
            </cmd_class>
            """;

        // Act
        var plan = Plan(xml).Single().Commands.Single().ValueReport!;

        // Assert
        Assert.Equal(["Level"], plan.Values.Select(value => value.Label));
    }

    [Fact]
    public void WhenAReportAndItsGetSpellAFieldInADifferentCase_ThenThatFieldIsAKey()
    {
        // Act
        var plan = GetValueReport("SecurityPanelZoneStateReport");

        // Assert
        Assert.Equal(["Zone number"], plan.Values.Where(value => value.IsKey).Select(value => value.Label));
    }

    [Fact]
    public void WhenAReportWithAUnitTableHasNoDecimal_ThenPlanningFails()
    {
        // Arrange
        const string xml = """
            <cmd_class key="0x43" version="1" name="COMMAND_CLASS_THERMOSTAT_SETPOINT" help="Command Class Thermostat Setpoint">
              <cmd key="0x03" name="THERMOSTAT_SETPOINT_REPORT" help="Thermostat Setpoint Report"><param key="0x00" name="Level" type="BYTE" /></cmd>
            </cmd_class>
            """;

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Plan(xml));
        Assert.Equal("ThermostatSetpointReport has a unit table but no decimal value.", exception.Message);
    }

    [Fact]
    public void WhenAReportLacksAScaleFieldOfItsUnitTable_ThenPlanningFails()
    {
        // Arrange
        const string xml = """
            <cmd_class key="0x32" version="1" name="COMMAND_CLASS_METER" help="Command Class Meter">
              <cmd key="0x02" name="METER_REPORT" help="Meter Report">
                <param key="0x00" name="Properties1" type="STRUCT_BYTE">
                  <bitfield key="0x00" fieldname="Size" fieldmask="0x07" />
                  <bitfield key="0x01" fieldname="Scale bits 10" fieldmask="0x18" shifter="3" />
                  <bitfield key="0x02" fieldname="Precision" fieldmask="0xE0" shifter="5" />
                </param>
                <param key="0x01" name="Meter Value" type="VARIANT"><variant paramoffs="0" sizemask="0x07" /></param>
              </cmd>
            </cmd_class>
            """;

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Plan(xml));
        Assert.Equal("The unit table of MeterReport names the scale field 'Scale bit 2', which the report lacks.", exception.Message);
    }

    [Theory]
    [InlineData("Precision 2", "precision")]
    [InlineData("Scale 2", "scale")]
    public void WhenTheSizeByteOfADecimalHasTwoPrecisionOrScaleFields_ThenPlanningFails(string secondField, string kind)
    {
        // Arrange
        var xml = $$"""
            <cmd_class key="0xF0" version="1" name="COMMAND_CLASS_TEST" help="Command Class Test">
              <cmd key="0x03" name="TEST_REPORT" help="Test Report">
                <param key="0x00" name="Properties1" type="STRUCT_BYTE">
                  <bitfield key="0x00" fieldname="Size" fieldmask="0x07" />
                  <bitfield key="0x01" fieldname="{{secondField}}" fieldmask="0x08" shifter="3" />
                  <bitfield key="0x02" fieldname="Scale" fieldmask="0x10" shifter="4" />
                  <bitfield key="0x03" fieldname="Precision" fieldmask="0xE0" shifter="5" />
                </param>
                <param key="0x01" name="Value" type="VARIANT"><variant paramoffs="0" sizemask="0x07" /></param>
              </cmd>
            </cmd_class>
            """;

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Plan(xml));
        Assert.Equal($"The byte Properties1 of TestReport has more than one {kind} field.", exception.Message);
    }

    [Fact]
    public void WhenTheGetHasOnlyReservedBytes_ThenItIsParameterless()
    {
        // Arrange
        const string xml = """
            <cmd_class key="0xF0" version="1" name="COMMAND_CLASS_TEST" help="Command Class Test">
              <cmd key="0x02" name="TEST_GET" help="Test Get"><param key="0x00" name="Reserved" type="BYTE" /></cmd>
              <cmd key="0x03" name="TEST_REPORT" help="Test Report"><param key="0x00" name="Level" type="BYTE" /></cmd>
            </cmd_class>
            """;

        // Act
        var plan = Plan(xml).Single().Commands.Single(command => command.TypeName == "TestReport").ValueReport!;

        // Assert
        Assert.Equal("TestGet", plan.ParameterlessGet?.TypeName);
    }

    [Fact]
    public void WhenAReportHasAFlag_ThenItIsAFlagValue()
    {
        // Act
        var plan = GetValueReport("ThermostatFanModeReport");

        // Assert
        Assert.Equal([ReportValueKind.Number, ReportValueKind.Flag], plan.Values.Select(value => value.Kind));
    }

    [Fact]
    public void WhenAPrecisionFieldHasNoSizeFieldInItsByte_ThenPlanningFails()
    {
        // Arrange
        const string xml = """
            <cmd_class key="0xF0" version="1" name="COMMAND_CLASS_TEST" help="Command Class Test">
              <cmd key="0x03" name="TEST_REPORT" help="Test Report">
                <param key="0x00" name="Properties1" type="STRUCT_BYTE">
                  <bitfield key="0x00" fieldname="Balance Precision" fieldmask="0xE0" shifter="5" />
                  <bitfield key="0x01" fieldname="Reserved" fieldmask="0x1F" />
                </param>
                <param key="0x01" name="Balance Value" type="DWORD" />
              </cmd>
            </cmd_class>
            """;

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Plan(xml));
        Assert.Equal("TestReport has the precision field 'Balance Precision', which belongs to no decimal value (a size field in its byte is missing or does not size a bytes parameter); leave its command class out of the value reports.", exception.Message);
    }

    [Fact]
    public void WhenTheScaleOfADecimalIsAnEnum_ThenItIsTheScaleOfTheDecimal()
    {
        // Act
        var plan = GetValueReport("HumidityControlSetpointReport");

        // Assert
        Assert.Equal(["Setpoint Type", "Value"], plan.Values.Select(value => value.Label));
        Assert.Equal("Scale", plan.Values.Single(value => value.Kind == ReportValueKind.Decimal).ScaleExpression);
    }

    [Theory]
    [InlineData("ThermostatSetpointReport")]
    [InlineData("HumidityControlSetpointReport")]
    public void WhenASetpointReportIsPlanned_ThenItHasAUnitTable(string typeName)
    {
        // Act
        var plan = GetValueReport(typeName);

        // Assert
        Assert.True(plan.HasUnitTable);
    }

    [Fact]
    public void WhenTheGetNamesTheScaleOfADecimal_ThenTheScaleIsNoKey()
    {
        // Act
        var plan = GetValueReport("SensorMultilevelReport");

        // Assert
        Assert.Equal(["Sensor Type"], plan.Values.Where(value => value.IsKey).Select(value => value.Label));
    }

    [Fact]
    public void WhenTheGetHasAParameterThatTheReportLacks_ThenTheReportHasNoKeyAndIsNotRead()
    {
        // Act
        var plan = GetValueReport("IndicatorReport");

        // Assert
        Assert.Equal(["Indicator 0 Value"], plan.Values.Select(value => value.Label));
        Assert.DoesNotContain(plan.Values, value => value.IsKey);
        Assert.Null(plan.ParameterlessGet);
    }

    [Fact]
    public void WhenOverridesNameTheKeysOfAReport_ThenTheyReplaceTheKeysOfItsGet()
    {
        // Act
        var plan = GetValueReport("NotificationReport");

        // Assert
        Assert.Equal(["V1 Alarm Type", "Notification Type"], plan.Values.Where(value => value.IsKey).Select(value => value.Label));
    }

    [Fact]
    public void WhenTwoValuesOfAReportWouldHaveTheSameName_ThenPlanningFails()
    {
        // Arrange
        const string xml = """
            <cmd_class key="0xF0" version="1" name="COMMAND_CLASS_TEST" help="Command Class Test">
              <cmd key="0x03" name="TEST_REPORT" help="Test Report">
                <param key="0x00" name="Properties1" type="STRUCT_BYTE"><bitfield key="0x00" fieldname="Level" fieldmask="0x0F" /></param>
                <param key="0x01" name="LEVEL" type="BYTE" />
              </cmd>
            </cmd_class>
            """;

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Plan(xml));
        Assert.Equal("TestReport would have two values named Level.", exception.Message);
    }

    [Fact]
    public void WhenAKeysOverrideNamesNoValueOfTheReport_ThenPlanningFails()
    {
        // Arrange
        var overrides = new ZWaveGeneratorOverrides { ValueReportKeys = [new ValueReportKeysOverride { CommandClass = "COMMAND_CLASS_TEST", Command = "TEST_REPORT", Keys = ["Missing"] }] };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Plan(TestCommandClass, overrides));
        Assert.Equal("The value report keys override for COMMAND_CLASS_TEST TEST_REPORT names 'Missing', which is no value of the report.", exception.Message);
    }

    [Fact]
    public void WhenAKeysOverrideTargetsACommandWithoutValues_ThenPlanningFails()
    {
        // Arrange
        var overrides = new ZWaveGeneratorOverrides { ValueReportKeys = [new ValueReportKeysOverride { CommandClass = "COMMAND_CLASS_TEST", Command = "TEST_GET", Keys = ["Type"] }] };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Plan(TestCommandClass, overrides));
        Assert.Equal("The value report keys override for COMMAND_CLASS_TEST TEST_GET applies to a command without values.", exception.Message);
    }

    [Fact]
    public void WhenACommandClassIsLeftOutByTheOverrides_ThenItsReportsHaveNoValues()
    {
        // Arrange
        var overrides = new ZWaveGeneratorOverrides { ValueReportExcludedCommandClasses = ["COMMAND_CLASS_TEST"] };

        // Act
        var plan = Plan(TestCommandClass, overrides).Single();

        // Assert
        Assert.All(plan.Commands, command => Assert.Null(command.ValueReport));
    }

    [Fact]
    public void WhenAUnitTableBelongsToNoReport_ThenGenerationFails()
    {
        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => ValueUnitTables.ThrowIfUnused([]));
        Assert.Contains("COMMAND_CLASS_THERMOSTAT_SETPOINT THERMOSTAT_SETPOINT_REPORT", exception.Message);
    }

    private static IReadOnlyList<CommandClassPlan> Plan(string commandClasses, ZWaveGeneratorOverrides? overrides = null)
        => ValueReportPlanner.Apply(CommandPlanner.Plan(ZWaveXmlReader.Read(XDocument.Parse($"<zw_classes>{commandClasses}</zw_classes>"), overrides ?? new ZWaveGeneratorOverrides())));

    private static CommandPlan GetCommand(string typeName)
        => Plans.SelectMany(plan => plan.Commands).Single(command => command.TypeName == typeName);

    private static ValueReportPlan GetValueReport(string typeName) => GetCommand(typeName).ValueReport!;
}
