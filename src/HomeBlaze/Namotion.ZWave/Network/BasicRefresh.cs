using System.Collections.Frozen;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Network;

/// <summary>
/// The Basic Get of the dynamic part, following zwave-js (<c>Endpoint.maySupportBasicCC</c>): an endpoint that supports
/// Basic is read only when it supports none of the actuator command classes, whose own Get reads its state, and when its
/// device class may support Basic. The device classes that must not are those zwave-js marks, such as remote and wall
/// controllers, meters and some sensors, which list Basic for compatibility only.
/// </summary>
internal static class BasicRefresh
{
    private static readonly FrozenSet<ZWaveCommandClassId> ActuatorCommandClasses =
    [
        ZWaveCommandClassId.BarrierOperator,
        ZWaveCommandClassId.SwitchBinary,
        ZWaveCommandClassId.SwitchColor,
        ZWaveCommandClassId.DoorLock,
        ZWaveCommandClassId.SwitchMultilevel,
        ZWaveCommandClassId.SimpleAvControl,
        ZWaveCommandClassId.SoundSwitch,
        ZWaveCommandClassId.ThermostatSetpoint,
        ZWaveCommandClassId.ThermostatMode,
        ZWaveCommandClassId.WindowCovering
    ];

    // Remote Controller and Meter as generic classes.
    private static readonly FrozenSet<byte> GenericClassesWithoutBasic = [0x01, 0x31];

    // Gateway, Notification Sensor, Repeater Slave, IR Repeater, Basic Wall Controller, Routing Multilevel Sensor and
    // Secure Keypad as (generic, specific) classes.
    private static readonly FrozenSet<(byte Generic, byte Specific)> SpecificClassesWithoutBasic =
    [
        (0x02, 0x07),
        (0x07, 0x01),
        (0x0F, 0x01),
        (0x0F, 0x03),
        (0x18, 0x01),
        (0x21, 0x01),
        (0x40, 0x0B)
    ];

    /// <summary>Reads Basic when the endpoint supports it and the rule of the class summary allows it; a missing report is ignored.</summary>
    public static Task RunAsync(ZWaveEndpoint endpoint, EndpointState state, CancellationToken cancellationToken) =>
        IsRead(endpoint, state) ? endpoint.GetOrNullAsync<BasicReport>(new BasicGet(), null, cancellationToken) : Task.CompletedTask;

    private static bool IsRead(ZWaveEndpoint endpoint, EndpointState state)
    {
        var protocolInfo = endpoint.Node.ProtocolInfo;
        var (generic, specific) = endpoint.Index == 0
            ? (protocolInfo.GenericDeviceClass, protocolInfo.SpecificDeviceClass)
            : (state.GenericDeviceClass, state.SpecificDeviceClass);
        return state.Supported.ContainsKey(ZWaveCommandClassId.Basic)
            && !state.Supported.Keys.Any(ActuatorCommandClasses.Contains)
            && !GenericClassesWithoutBasic.Contains(generic)
            && !SpecificClassesWithoutBasic.Contains((generic, specific));
    }
}
