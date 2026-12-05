using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.Devices.ZWave.Tests.Testing;

/// <summary>Simulated nodes for the device library's tests, beside the SDK's presets in <see cref="SimulatedNodes"/>.</summary>
internal static class TestNodes
{
    /// <summary>Protocol info of a listening routing multilevel switch (generic 0x11, specific 0x01).</summary>
    public static readonly byte[] ListeningMultilevelSwitchProtocolInfo = [0xD3, 0x9C, 0x01, 0x04, 0x11, 0x01];

    /// <summary>Protocol info of a listening routing window covering (generic 0x09, specific 0x01).</summary>
    public static readonly byte[] ListeningWindowCoveringProtocolInfo = [0xD3, 0x9C, 0x01, 0x04, 0x09, 0x01];

    /// <summary>Protocol info of a listening routing thermostat (generic 0x08, specific 0x06).</summary>
    public static readonly byte[] ListeningThermostatProtocolInfo = [0xD3, 0x9C, 0x01, 0x04, 0x08, 0x06];

    /// <summary>
    /// A wall switch with two scene buttons: Binary Switch v1 (off), Central Scene v1 with two scenes, Manufacturer
    /// Specific v2 (ZW090) and Version v2.
    /// </summary>
    public static SimulatedNode SceneSwitch(byte nodeId) =>
        new SimulatedNode(nodeId, SimulatedNodes.ListeningSwitchProtocolInfo, ZWaveCommandClassId.SwitchBinary, ZWaveCommandClassId.CentralScene, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<SwitchBinaryGet>(_ => new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off })
            .On<CentralSceneSupportedGet>(_ => new CentralSceneSupportedReport { Payload = new byte[] { 2 } })
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 0x0086, ProductTypeId = 0x0001, ProductId = 0x005A })
            .AnswersVersions(new() { [ZWaveCommandClassId.SwitchBinary] = 1, [ZWaveCommandClassId.CentralScene] = 1, [ZWaveCommandClassId.ManufacturerSpecific] = 2, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 0));

    /// <summary>
    /// A sensor with Binary Sensor v1, which has no supported report, so its components come from reports, and a button:
    /// Central Scene v1 with one scene, Manufacturer Specific v2 (ZW090) and Version v2. A Binary Sensor Get reports idle.
    /// </summary>
    public static SimulatedNode BinarySensorVersion1WithButton(byte nodeId) =>
        new SimulatedNode(nodeId, SimulatedNodes.ListeningSwitchProtocolInfo, ZWaveCommandClassId.SensorBinary, ZWaveCommandClassId.CentralScene, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<SensorBinaryGet>(_ => new SensorBinaryReport { SensorValue = SensorBinarySensorValue.Idle })
            .On<CentralSceneSupportedGet>(_ => new CentralSceneSupportedReport { Payload = new byte[] { 1 } })
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 0x0086, ProductTypeId = 0x0001, ProductId = 0x005A })
            .AnswersVersions(new() { [ZWaveCommandClassId.SensorBinary] = 1, [ZWaveCommandClassId.CentralScene] = 1, [ZWaveCommandClassId.ManufacturerSpecific] = 2, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 0));

    /// <summary>
    /// A thermostat: Thermostat Mode v3 (heat), which no typed component maps, on the thermostat device class, Manufacturer
    /// Specific v2 (ZW090) and Version v2.
    /// </summary>
    public static SimulatedNode Thermostat(byte nodeId) =>
        new SimulatedNode(nodeId, ListeningThermostatProtocolInfo, ZWaveCommandClassId.ThermostatMode, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<ThermostatModeGet>(_ => new ThermostatModeReport { Mode = ThermostatModeMode.Heat })
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 0x0086, ProductTypeId = 0x0001, ProductId = 0x005A })
            .AnswersVersions(new() { [ZWaveCommandClassId.ThermostatMode] = 3, [ZWaveCommandClassId.ManufacturerSpecific] = 2, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 0));

    /// <summary>A Central Scene notification of scene 1, pressed once, with the given sequence number.</summary>
    public static CentralSceneNotification ScenePressedOnce(byte sequenceNumber) => new()
    {
        SequenceNumber = sequenceNumber,
        SceneNumber = 1,
        KeyAttributes = CentralSceneKeyAttributes.KeyPressed1Time,
        SlowRefresh = false
    };

    /// <summary>
    /// A dimmer: Multilevel Switch v1 on a multilevel switch device class, Manufacturer Specific v2 (ZW090) and Version v2.
    /// A Set stores the level (0xFF restores the last level above 0, 99 at first), and a Get reports it.
    /// </summary>
    public static SimulatedNode Dimmer(byte nodeId) =>
        WithMultilevelSwitch(new SimulatedNode(nodeId, ListeningMultilevelSwitchProtocolInfo, ZWaveCommandClassId.SwitchMultilevel, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version))
            .AnswersVersions(new() { [ZWaveCommandClassId.SwitchMultilevel] = 1, [ZWaveCommandClassId.ManufacturerSpecific] = 2, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 0));

    /// <summary>
    /// A roller shutter: Multilevel Switch v1 on the window covering device class, Manufacturer Specific v2 (ZW090) and
    /// Version v2, closed (level 0) at first. A Set stores the level, and a Get reports it.
    /// </summary>
    public static SimulatedNode RollerShutter(byte nodeId) =>
        WithMultilevelSwitch(new SimulatedNode(nodeId, ListeningWindowCoveringProtocolInfo, ZWaveCommandClassId.SwitchMultilevel, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version))
            .AnswersVersions(new() { [ZWaveCommandClassId.SwitchMultilevel] = 1, [ZWaveCommandClassId.ManufacturerSpecific] = 2, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 0));

    /// <summary>
    /// An actuator with Basic only, on the binary switch (generic 0x10) or multilevel switch (generic 0x11) device class,
    /// with Manufacturer Specific v2 (ZW090) and Version v2. A Set stores the value (0xFF restores the last value above 0,
    /// 99 at first), and a Get reports it.
    /// </summary>
    public static SimulatedNode BasicOnly(byte nodeId, bool isMultilevel)
    {
        var level = new Level();
        return new SimulatedNode(nodeId, isMultilevel ? ListeningMultilevelSwitchProtocolInfo : SimulatedNodes.ListeningSwitchProtocolInfo, ZWaveCommandClassId.Basic, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<BasicGet>(_ => new BasicReport { CurrentValue = level.Current })
            .On<BasicSet>(set =>
            {
                level.Set(set.Value);
                return null;
            })
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 0x0086, ProductTypeId = 0x0001, ProductId = 0x005A })
            .AnswersVersions(new() { [ZWaveCommandClassId.Basic] = 1, [ZWaveCommandClassId.ManufacturerSpecific] = 2, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 0));
    }

    private static SimulatedNode WithMultilevelSwitch(SimulatedNode node)
    {
        var level = new Level();
        return node
            .On<SwitchMultilevelGet>(_ => new SwitchMultilevelReport { CurrentValue = level.Current })
            .On<SwitchMultilevelSet>(set =>
            {
                level.Set(set.Value);
                return null;
            })
            .On<SwitchMultilevelStopLevelChange>(_ => null)
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 0x0086, ProductTypeId = 0x0001, ProductId = 0x005A });
    }

    // The node answers on the simulator's thread while the test reads nothing of it, so plain fields suffice.
    private sealed class Level
    {
        private byte _lastOnLevel = 99;

        public byte Current { get; private set; }

        public void Set(byte value)
        {
            Current = value == 0xFF ? _lastOnLevel : value;
            if (Current > 0)
            {
                _lastOnLevel = Current;
            }
        }
    }
}
