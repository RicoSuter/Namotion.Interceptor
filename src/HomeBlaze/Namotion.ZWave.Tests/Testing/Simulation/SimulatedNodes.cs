using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Tests.Testing.Simulation;

/// <summary>
/// Presets of simulated nodes; each answers the requests of its command classes with fixed values.
/// </summary>
internal static class SimulatedNodes
{
    /// <summary>Protocol info of a listening routing binary switch (generic 0x10, specific 0x01), protocol version 3.</summary>
    public static readonly byte[] ListeningSwitchProtocolInfo = [0xD3, 0x9C, 0x01, 0x04, 0x10, 0x01];

    /// <summary>Protocol info of a binary switch that listens every 1000 ms (FLiRS).</summary>
    public static readonly byte[] FrequentListeningSwitchProtocolInfo = [0x53, 0xDC, 0x01, 0x04, 0x10, 0x01];

    /// <summary>Protocol info of a sleeping multilevel sensor (generic 0x21, specific 0x01).</summary>
    public static readonly byte[] SleepingSensorProtocolInfo = [0x53, 0x9C, 0x00, 0x04, 0x21, 0x01];

    /// <summary>
    /// A plug: Binary Switch v1, Manufacturer Specific v2 (the identity of the Aeotec Z-Stick Gen5, which the device
    /// database knows as ZW090), Version v2. The switch is off and turns on with a Set.
    /// </summary>
    public static SimulatedNode BinarySwitch(byte nodeId, byte[]? protocolInfo = null)
    {
        var isOn = false;
        return new SimulatedNode(nodeId, protocolInfo ?? ListeningSwitchProtocolInfo, ZWaveCommandClassId.SwitchBinary, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<SwitchBinaryGet>(_ => new SwitchBinaryReport { CurrentValue = isOn ? SwitchBinaryCurrentValue.On : SwitchBinaryCurrentValue.Off })
            .On<SwitchBinarySet>(set =>
            {
                isOn = set.TargetValue != SwitchBinaryTargetValue.Off;
                return null;
            })
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 0x0086, ProductTypeId = 0x0001, ProductId = 0x005A })
            .AnswersVersions(new() { [ZWaveCommandClassId.SwitchBinary] = 1, [ZWaveCommandClassId.ManufacturerSpecific] = 2, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 2));
    }

    /// <summary>
    /// A battery multisensor: Wake Up v2 (interval 3600 s to node 1), Battery v1 (87 %), Multilevel Sensor v5 (temperature
    /// 21.5 °C in scale 0), Manufacturer Specific v1, Version v2. Asleep until <see cref="SimulatedController.WakeUp"/>.
    /// </summary>
    public static SimulatedNode SleepingSensor(byte nodeId) =>
        new SimulatedNode(nodeId, SleepingSensorProtocolInfo, ZWaveCommandClassId.WakeUp, ZWaveCommandClassId.Battery, ZWaveCommandClassId.SensorMultilevel, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<BatteryGet>(_ => new BatteryReport { BatteryLevel = 87 })
            .On<WakeUpIntervalGet>(_ => new WakeUpIntervalReport { Seconds = 3600, NodeId = SimulatedController.OwnNodeId })
            .On<WakeUpIntervalCapabilitiesGet>(_ => new WakeUpIntervalCapabilitiesReport { MinimumWakeUpIntervalSeconds = 300, MaximumWakeUpIntervalSeconds = 86400, DefaultWakeUpIntervalSeconds = 3600, WakeUpIntervalStepSeconds = 60, WakeUpOnDemand = false })
            .On<SensorMultilevelSupportedGetSensor>(_ => new SensorMultilevelSupportedSensorReport { BitMask = new byte[] { 0x01 } })
            .On<SensorMultilevelSupportedGetScale>(get => new SensorMultilevelSupportedScaleReport { SensorType = get.SensorType, ScaleBitMask = 0x01 })
            .On<SensorMultilevelGet>(_ => new SensorMultilevelReport { SensorType = SensorMultilevelSensorType.Temperature, Scale = 0, Precision = 1, SensorValue = new byte[] { 0x00, 0xD7 } })
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 0x0086, ProductTypeId = 0x0002, ProductId = 0x0064 })
            .AnswersVersions(new() { [ZWaveCommandClassId.WakeUp] = 2, [ZWaveCommandClassId.Battery] = 1, [ZWaveCommandClassId.SensorMultilevel] = 5, [ZWaveCommandClassId.ManufacturerSpecific] = 1, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 0));

    /// <summary>
    /// A Z-Wave Plus plug: Z-Wave Plus Info v2, Binary Switch v1 (off), Association v2 with the lifeline of
    /// <see cref="AnswersLifeline"/>, Manufacturer Specific v2 (ZW090), Version v2.
    /// </summary>
    public static SimulatedNode ZWavePlusSwitchWithLifeline(byte nodeId, byte maxNodes, params byte[] lifeline) =>
        new SimulatedNode(nodeId, ListeningSwitchProtocolInfo, ZWaveCommandClassId.ZWavePlusInfo, ZWaveCommandClassId.SwitchBinary, ZWaveCommandClassId.Association, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<SwitchBinaryGet>(_ => new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off })
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 0x0086, ProductTypeId = 0x0001, ProductId = 0x005A })
            .AnswersLifeline(maxNodes, lifeline)
            .AnswersVersions(new() { [ZWaveCommandClassId.ZWavePlusInfo] = 2, [ZWaveCommandClassId.SwitchBinary] = 1, [ZWaveCommandClassId.Association] = 2, [ZWaveCommandClassId.ManufacturerSpecific] = 2, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 2));

    /// <summary>
    /// A thermostat: Battery v1 (87 %), Thermostat Setpoint in the given version with the given supported bit mask, whose
    /// Get answers 21.5 °C for the answered setpoint types and nothing for the others, Manufacturer Specific v2 and Version v2.
    /// </summary>
    public static SimulatedNode Thermostat(byte nodeId, byte thermostatSetpointVersion, byte[] supportedBitMask, params ThermostatSetpointSetpointType[] answeredTypes) =>
        new SimulatedNode(nodeId, ListeningSwitchProtocolInfo, ZWaveCommandClassId.Battery, ZWaveCommandClassId.ThermostatSetpoint, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<BatteryGet>(_ => new BatteryReport { BatteryLevel = 87 })
            .On<ThermostatSetpointSupportedGet>(_ => new ThermostatSetpointSupportedReport { BitMask = supportedBitMask })
            .On<ThermostatSetpointGet>(get => answeredTypes.Contains(get.SetpointType)
                ? new ThermostatSetpointReport { SetpointType = get.SetpointType, Scale = 0, Precision = 1, Value = new byte[] { 0x00, 0xD7 } }
                : null)
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 0x0086, ProductTypeId = 0x0001, ProductId = 0x005A })
            .AnswersVersions(new() { [ZWaveCommandClassId.Battery] = 1, [ZWaveCommandClassId.ThermostatSetpoint] = thermostatSetpointVersion, [ZWaveCommandClassId.ManufacturerSpecific] = 2, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 0));

    /// <summary>
    /// A double switch: Multi Channel v4 with two individual endpoints that each have Binary Switch v1, on a root with
    /// Manufacturer Specific v2 and Version v2.
    /// </summary>
    public static SimulatedNode MultiChannelSwitch(byte nodeId)
    {
        var node = new SimulatedNode(nodeId, ListeningSwitchProtocolInfo, ZWaveCommandClassId.MultiChannel, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<MultiChannelEndPointGet>(_ => new MultiChannelEndPointReport { Identical = false, Dynamic = false, IndividualEndPoints = 2, AggregatedEndPoints = 0 })
            .On<MultiChannelCapabilityGet>(get => new MultiChannelCapabilityReport { EndPoint = get.EndPoint, Dynamic = false, GenericDeviceClass = 0x10, SpecificDeviceClass = 0x01, CommandClassList = new byte[] { (byte)ZWaveCommandClassId.SwitchBinary } })
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 0x0086, ProductTypeId = 0x0003, ProductId = 0x0084 })
            .AnswersVersions(new() { [ZWaveCommandClassId.MultiChannel] = 4, [ZWaveCommandClassId.ManufacturerSpecific] = 2, [ZWaveCommandClassId.Version] = 2, [ZWaveCommandClassId.SwitchBinary] = 1 }, firmware: (2, 1));
        foreach (var endpoint in new byte[] { 1, 2 })
        {
            node.On<SwitchBinaryGet>(_ => new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off }, endpoint);
            node.On<SwitchBinarySet>(_ => null, endpoint);
        }

        return node;
    }

    /// <summary>
    /// A Z-Wave Plus double switch: Multi Channel v4 with two endpoints that have Binary Switch v1 only, on a root with
    /// Z-Wave Plus Info v2, Association v2, Multi Channel Association in the given version with the lifeline of
    /// <see cref="AnswersLifeline"/>, Manufacturer Specific v2 and Version v2.
    /// </summary>
    public static SimulatedNode ZWavePlusMultiChannelSwitchWithLifeline(byte nodeId, byte multiChannelAssociationVersion, byte maxNodes, params byte[] lifeline)
    {
        var node = new SimulatedNode(nodeId, ListeningSwitchProtocolInfo, ZWaveCommandClassId.ZWavePlusInfo, ZWaveCommandClassId.MultiChannel, ZWaveCommandClassId.Association, ZWaveCommandClassId.MultiChannelAssociation, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<MultiChannelEndPointGet>(_ => new MultiChannelEndPointReport { Identical = false, Dynamic = false, IndividualEndPoints = 2, AggregatedEndPoints = 0 })
            .On<MultiChannelCapabilityGet>(get => new MultiChannelCapabilityReport { EndPoint = get.EndPoint, Dynamic = false, GenericDeviceClass = 0x10, SpecificDeviceClass = 0x01, CommandClassList = new byte[] { (byte)ZWaveCommandClassId.SwitchBinary } })
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 0x0086, ProductTypeId = 0x0003, ProductId = 0x0084 })
            .AnswersLifeline(maxNodes, lifeline)
            .AnswersVersions(new() { [ZWaveCommandClassId.ZWavePlusInfo] = 2, [ZWaveCommandClassId.MultiChannel] = 4, [ZWaveCommandClassId.Association] = 2, [ZWaveCommandClassId.MultiChannelAssociation] = multiChannelAssociationVersion, [ZWaveCommandClassId.ManufacturerSpecific] = 2, [ZWaveCommandClassId.Version] = 2, [ZWaveCommandClassId.SwitchBinary] = 1 }, firmware: (2, 1));
        foreach (var endpoint in new byte[] { 1, 2 })
        {
            node.On<SwitchBinaryGet>(_ => new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off }, endpoint);
        }

        return node;
    }

    /// <summary>A listening node without power: never acknowledges.</summary>
    public static SimulatedNode Dead(byte nodeId) =>
        new(nodeId, ListeningSwitchProtocolInfo, ZWaveCommandClassId.SwitchBinary) { IsDead = true };

    /// <summary>
    /// Answers Association and Multi Channel Association Get and Set of group 1, the lifeline, from one list of
    /// destinations that starts with <paramref name="nodeIds"/> and holds at most <paramref name="maxNodes"/>, like a node
    /// that shares its node list between both command classes. Other groups get no answer.
    /// </summary>
    public static SimulatedNode AnswersLifeline(this SimulatedNode node, byte maxNodes, params byte[] nodeIds)
    {
        var lifeline = new SimulatedLifeline(maxNodes, nodeIds);
        return node
            .On<AssociationGet>(get => get.GroupingIdentifier == 1 ? lifeline.CreateAssociationReport() : null)
            .On<AssociationSet>(set =>
            {
                if (set.GroupingIdentifier == 1)
                {
                    lifeline.AddNodeIds(set.NodeId.Span);
                }

                return null;
            })
            .On<MultiChannelAssociationGet>(get => get.GroupingIdentifier == 1 ? lifeline.CreateMultiChannelAssociationReport() : null)
            .On<MultiChannelAssociationSet>(set =>
            {
                if (set.Payload.Span is [1, .. var destinations])
                {
                    lifeline.AddDestinations(destinations);
                }

                return null;
            });
    }

    /// <summary>Answers Version Get with the firmware and Version Command Class Get with the given versions (0 for any other).</summary>
    public static SimulatedNode AnswersVersions(this SimulatedNode node, Dictionary<ZWaveCommandClassId, byte> versions, (byte Major, byte Minor) firmware) =>
        node.On<VersionGet>(_ => new VersionReport { ZWaveLibraryType = 0x03, ZWaveProtocolVersion = 4, ZWaveProtocolSubVersion = 54, Firmware0Version = firmware.Major, Firmware0SubVersion = firmware.Minor })
            .On<VersionCommandClassGet>(get => new VersionCommandClassReport { RequestedCommandClass = get.RequestedCommandClass, CommandClassVersion = versions.GetValueOrDefault(get.RequestedCommandClass) });
}
