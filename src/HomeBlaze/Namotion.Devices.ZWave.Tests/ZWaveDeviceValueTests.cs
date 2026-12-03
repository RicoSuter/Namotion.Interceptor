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
        var value = device.Values["0-Thermostat Setpoint Heating 1"];
        Assert.Equal("Thermostat Setpoint Heating 1", value.Label);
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
        var value = device.Values["0-Thermostat Setpoint Heating 1"];

        // Act
        device.ApplyCommand(Received(Setpoint(0x00, 0xDC, scale: 0)), Timestamp);

        // Assert
        Assert.Same(value, Assert.Single(device.Values).Value);
        Assert.Equal(22.0m, value.Value);
    }

    [Fact]
    public void WhenASetpointHasAScaleWithoutAUnit_ThenItGetsItsOwnEntry()
    {
        // Arrange
        var device = CreateReconciled(Thermostat);
        device.ApplyCommand(Received(Setpoint(0x00, 0xD7, scale: 0)), Timestamp);

        // Act
        device.ApplyCommand(Received(Setpoint(0x00, 0xD7, scale: 3)), Timestamp);

        // Assert
        var value = device.Values["0-Thermostat Setpoint Heating 1 scale 3"];
        Assert.Equal(21.5m, value.Value);
        Assert.Null(value.Unit);
        Assert.Equal(2, device.Values.Count);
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
        var value = device.Values["1-Door Lock Operation Current Door Lock Mode"];
        Assert.Equal(255m, value.Value);
        Assert.Equal("Door Secured", value.Text);
        Assert.Equal(6, device.Values.Count);
        Assert.DoesNotContain("1-Door Lock Operation Duration", device.Values.Keys);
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
        var value = device.Values["0-Thermostat Mode"];

        // Act
        device.ApplyFacts(Facts.Node(Facts.Endpoint(0, 0x08, 0x06, (ZWaveCommandClassId.ThermostatMode, 3), (ZWaveCommandClassId.SwitchBinary, 1))));
        device.ReconcileComponents();

        // Assert
        Assert.Same(value, device.Values["0-Thermostat Mode"]);
        Assert.Equal("Heat", value.Text);
        Assert.NotNull(device.Switches[0]);
    }

    [Fact]
    public void WhenTwoValuesWouldGetTheSameName_ThenTheFirstEntryKeepsItsValue()
    {
        // Arrange
        var device = CreateReconciled(Thermostat);
        device.ApplyCommand(Received(new TestValueReport(ZWaveCommandClassId.ThermostatMode, 0x03, "Thermostat Mode", new ZWaveReportValue("Mode", 1m, "Heat", null, false, null))), Timestamp);

        // Act
        device.ApplyCommand(Received(new TestValueReport(ZWaveCommandClassId.ThermostatMode, 0x07, "Thermostat Mode", new ZWaveReportValue("Mode", 2m, "Cool", null, false, null))), Timestamp);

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

    private static ThermostatSetpointReport Setpoint(byte high, byte low, byte scale) => new()
    {
        SetpointType = ThermostatSetpointSetpointType.Heating1,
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
