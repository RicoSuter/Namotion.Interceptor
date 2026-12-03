using Namotion.Devices.ZWave.Mapping;
using Namotion.Devices.ZWave.Tests.Testing;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave.Tests;

public class ZWaveDeviceValueTests
{
    private static readonly DateTimeOffset Timestamp = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    private static readonly ZWaveNodeFacts Thermostat = Facts.Node(
        Facts.Endpoint(0, 0x08, 0x06, (ZWaveCommandClassId.ThermostatMode, 3), (ZWaveCommandClassId.ThermostatSetpoint, 3)));

    [Fact]
    public void WhenAThermostatSetpointIsReported_ThenAValueEntryNamedAfterItsTypeHoldsIt()
    {
        // Arrange
        var device = CreateReconciled(Thermostat);

        // Act
        device.ApplyCommand(Received(Setpoint(0x00, 0xD7, scale: 0)), Timestamp);

        // Assert
        var value = device.Values["0-ThermostatSetpoint-Heating1-Value-Scale0"];
        Assert.Equal("Thermostat Setpoint Heating 1 (°C)", value.Label);
        Assert.Equal(21.5m, value.Value);
        Assert.Null(value.Text);
        Assert.Equal("°C", value.Unit);
        Assert.Equal(ZWaveCommandClassId.ThermostatSetpoint, value.Source);
        Assert.Equal("Tune", value.IconName);
        Assert.Equal(Timestamp, value.LastUpdated);
    }

    [Fact]
    public void WhenASecondSetpointReportArrives_ThenItUpdatesTheSameEntry()
    {
        // Arrange
        var device = CreateReconciled(Thermostat);
        device.ApplyCommand(Received(Setpoint(0x00, 0xD7, scale: 0)), Timestamp);
        var value = device.Values["0-ThermostatSetpoint-Heating1-Value-Scale0"];

        // Act
        device.ApplyCommand(Received(Setpoint(0x00, 0xDC, scale: 0)), Timestamp);

        // Assert
        Assert.Same(value, Assert.Single(device.Values).Value);
        Assert.Equal(22.0m, value.Value);
    }

    [Fact]
    public void WhenASetpointIsReportedInAnotherScale_ThenItGetsItsOwnEntryLabeledWithAScaleWithoutUnit()
    {
        // Arrange
        var device = CreateReconciled(Thermostat);
        device.ApplyCommand(Received(Setpoint(0x00, 0xD7, scale: 0)), Timestamp);

        // Act
        device.ApplyCommand(Received(Setpoint(0x00, 0xD7, scale: 3)), Timestamp);

        // Assert
        var value = device.Values["0-ThermostatSetpoint-Heating1-Value-Scale3"];
        Assert.Equal("Thermostat Setpoint Heating 1 scale 3", value.Label);
        Assert.Equal(21.5m, value.Value);
        Assert.Null(value.Unit);
        Assert.Equal(2, device.Values.Count);
    }

    [Fact]
    public void WhenASetpointOfTypeNotSupportedIsReported_ThenNoEntryIsCreated()
    {
        // Arrange
        var device = CreateReconciled(Thermostat);

        // Act
        device.ApplyCommand(Received(Setpoint(0x00, 0xD7, scale: 0, ThermostatSetpointSetpointType.NotSupported)), Timestamp);

        // Assert
        Assert.Empty(device.Values);
    }

    [Fact]
    public void WhenAReportHasSeveralValues_ThenEachEntryAddsItsFieldAndFieldsTheReportLacksGetNone()
    {
        // Arrange
        var device = CreateReconciled(Facts.Node(Facts.Endpoint(0, 0x40, 0x01), Facts.Endpoint(1, 0x40, 0x01, (ZWaveCommandClassId.DoorLock, 1))));
        var report = Assert.IsType<DoorLockOperationReport>(ZWaveCommandDecoder.Decode([0x62, 0x03, 0xFF, 0x00, 0x00, 0xFE, 0xFE]));

        // Act
        device.ApplyCommand(Received(report, endpoint: 1), Timestamp);

        // Assert
        var value = device.Values["1-DoorLockOperation-CurrentDoorLockMode"];
        Assert.Equal("Door Lock Operation Current Door Lock Mode", value.Label);
        Assert.Equal(255m, value.Value);
        Assert.Equal("Door Secured", value.Text);
        Assert.Equal(6, device.Values.Count);
        Assert.DoesNotContain("1-DoorLockOperation-Duration", device.Values.Keys);
    }

    [Fact]
    public void WhenAColorSwitchReportArrives_ThenTheEntryIsNamedAndLabeledAfterTheColorComponent()
    {
        // Arrange
        var device = CreateReconciled(Facts.Node(Facts.Endpoint(0, 0x11, 0x01, (ZWaveCommandClassId.SwitchColor, 3))));
        var report = Assert.IsType<SwitchColorReport>(ZWaveCommandDecoder.Decode([0x33, 0x04, 0x02, 0xFF, 0x80, 0x00]));

        // Act
        device.ApplyCommand(Received(report), Timestamp);

        // Assert
        var value = device.Values["0-SwitchColor-Red-CurrentValue"];
        Assert.Equal("Color Switch Red Current Value", value.Label);
        Assert.Equal(255m, value.Value);
        Assert.Equal(128m, device.Values["0-SwitchColor-Red-TargetValue"].Value);
        Assert.DoesNotContain("0-SwitchColor-Red-Duration", device.Values.Keys);
    }

    [Fact]
    public void WhenATypedReportArrives_ThenItUpdatesItsTypedComponentAndNoValue()
    {
        // Arrange
        var device = CreateReconciled(Facts.Node(Facts.Endpoint(0, 0x10, 0x01, (ZWaveCommandClassId.SwitchBinary, 1))));

        // Act
        device.ApplyCommand(Received(new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.On }), Timestamp);

        // Assert
        Assert.True(device.Switches[0].IsOn);
        Assert.Empty(device.Values);
    }

    [Fact]
    public void WhenANewPlanIsApplied_ThenTheEntriesThatReportsCreatedAreKept()
    {
        // Arrange
        var device = CreateReconciled(Thermostat);
        device.ApplyCommand(Received(new ThermostatModeReport { Mode = ThermostatModeMode.Heat }), Timestamp);
        var value = device.Values["0-ThermostatMode-Mode"];

        // Act
        device.ApplyFacts(Facts.Node(Facts.Endpoint(0, 0x08, 0x06, (ZWaveCommandClassId.SwitchBinary, 1))));
        device.ReconcileComponents();

        // Assert
        Assert.Same(value, device.Values["0-ThermostatMode-Mode"]);
        Assert.Equal("Heat", value.Text);
        Assert.NotNull(device.Switches[0]);
    }

    [Fact]
    public void WhenTwoValuesWouldGetTheSameName_ThenTheFirstEntryKeepsItsValue()
    {
        // Arrange
        var device = CreateReconciled(Thermostat);
        device.ApplyCommand(Received(new TestValueReport(ZWaveCommandClassId.ThermostatMode, 0x03, "ThermostatMode", "Thermostat Mode", new ZWaveReportValue { Id = "Mode", Label = "Mode", Number = 1m, Text = "Heat" })), Timestamp);

        // Act
        device.ApplyCommand(Received(new TestValueReport(ZWaveCommandClassId.ThermostatMode, 0x07, "ThermostatMode", "Thermostat Mode", new ZWaveReportValue { Id = "Mode", Label = "Mode", Number = 2m, Text = "Cool" })), Timestamp);

        // Assert
        var value = Assert.Single(device.Values).Value;
        Assert.Equal(1m, value.Value);
        Assert.Equal("Heat", value.Text);
    }

    [Fact]
    public void WhenAValueReportArrivesBeforeTheInterviewIsComplete_ThenNoEntryIsCreated()
    {
        // Arrange
        var device = TestDevices.CreateDevice();
        device.ApplyFacts(Thermostat);

        // Act
        device.ApplyCommand(Received(new ThermostatModeReport { Mode = ThermostatModeMode.Heat }), Timestamp);

        // Assert
        Assert.Empty(device.Values);
    }

    [Theory]
    [InlineData(ZWaveCommandClassId.SensorMultilevel)]
    [InlineData(ZWaveCommandClassId.Meter)]
    [InlineData(ZWaveCommandClassId.SensorBinary)]
    public void WhenAReadingOfATypeThePlanLacksArrives_ThenNoValueEntryIsCreated(ZWaveCommandClassId commandClass)
    {
        // Arrange
        var (facts, report) = commandClass switch
        {
            ZWaveCommandClassId.SensorMultilevel => (
                Facts.Endpoint(0, 0x21, 0x01, (commandClass, 5)).WithReports(
                    new SensorMultilevelSupportedSensorReport { BitMask = new byte[] { 0x00, 0x40 } },
                    new SensorMultilevelSupportedScaleReport { SensorType = SensorMultilevelSensorType.Voltage, ScaleBitMask = 0x01 }),
                (IZWaveCommand)new SensorMultilevelReport { SensorType = SensorMultilevelSensorType.Current, Scale = 0, Precision = 1, SensorValue = new byte[] { 0x00, 0x7B } }),
            ZWaveCommandClassId.Meter => (
                Facts.Endpoint(0, 0x10, 0x01, (commandClass, 3)).WithReports(
                    new MeterSupportedReport { MeterType = MeterType.ElectricMeter, RateType = MeterSupportedReportRateType.ImportOnly, MeterReset = false, MST = false, ScaleSupported0 = 0x10 }),
                Meter(12.3m, scaleBits10: 1)),
            _ => (
                Facts.Endpoint(0, 0x20, 0x01, (commandClass, 2)).WithReports(
                    new SensorBinarySupportedSensorReport { BitMask = new byte[] { 0x80 } }),
                new SensorBinaryReport { SensorValue = SensorBinarySensorValue.DetectedAnEvent, SensorType = 5 })
        };
        var device = CreateReconciled(Facts.Node(facts));
        var plannedEntries = device.Values.Keys.ToArray();
        Assert.Single(plannedEntries);

        // Act
        device.ApplyCommand(Received(report), Timestamp);

        // Assert
        Assert.Equal(plannedEntries, device.Values.Keys);
    }

    // An electric meter reading with scale bit 2 set: scale 4 (V) for scaleBits10 0, scale 5 (A) for 1.
    private static MeterReport Meter(decimal value, byte scaleBits10) => new()
    {
        MeterType = MeterType.ElectricMeter,
        RateType = MeterReportRateType.Import,
        Precision = 1,
        ScaleBits10 = scaleBits10,
        ScaleBit2 = true,
        MeterValue = new byte[] { (byte)((int)(value * 10) >> 8), (byte)(int)(value * 10) }
    };

    private static ThermostatSetpointReport Setpoint(byte high, byte low, byte scale, ThermostatSetpointSetpointType type = ThermostatSetpointSetpointType.Heating1) => new()
    {
        SetpointType = type,
        Scale = scale,
        Precision = 1,
        Value = new[] { high, low }
    };

    private static ZWaveDevice CreateReconciled(ZWaveNodeFacts facts)
    {
        var device = TestDevices.CreateDevice();
        device.ApplyFacts(facts);
        device.ReconcileComponents();
        return device;
    }

    private static ZWaveReceivedCommand Received(IZWaveCommand command, byte endpoint = 0) =>
        new(command, endpoint, ZWaveEncapsulationLayers.None, null);
}
