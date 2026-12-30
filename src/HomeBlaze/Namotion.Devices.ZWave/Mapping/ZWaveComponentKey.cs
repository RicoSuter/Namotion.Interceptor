namespace Namotion.Devices.ZWave.Mapping;

/// <summary>
/// The identity of a component of a device: its kind and endpoint, the scene of a button, and the name of a generic
/// sensor or notification entry. Battery, tamper and buttons belong to the node and use endpoint 0.
/// </summary>
internal readonly record struct ZWaveComponentKey(ZWaveComponentKind Kind, byte Endpoint, int Scene = 0, string? Name = null)
{
    /// <summary>Gets whether the component belongs to the node rather than to one endpoint.</summary>
    public bool IsNodeLevel => Kind is ZWaveComponentKind.Battery or ZWaveComponentKind.Tamper or ZWaveComponentKind.Button;

    /// <summary>Gets whether the source command class selects the API of the component's operations.</summary>
    public bool IsActuator => Kind is ZWaveComponentKind.Switch or ZWaveComponentKind.Dimmer or ZWaveComponentKind.RollerShutter;

    /// <summary>Gets the dictionary key of a generic entry, such as <c>0-Voltage</c>.</summary>
    public string EntryName => $"{Endpoint}-{Name}";
}
