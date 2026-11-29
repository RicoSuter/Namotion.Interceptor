namespace Namotion.Devices.ZWave.HomeBlaze;

/// <summary>
/// The connection of a <see cref="ZWaveHub"/> as a form edits it: a serial port, or the host and port of a network bridge,
/// and the two options of the interview. Compares by value, so that a form detects unsaved changes.
/// </summary>
public sealed record ZWaveConnectionModel
{
    /// <summary>Gets or sets whether the stick is behind a network bridge instead of on a serial port.</summary>
    public bool IsNetworkBridge { get; set; }

    /// <summary>Gets or sets the serial port.</summary>
    public string? PortName { get; set; }

    /// <summary>Gets or sets the host of the network bridge.</summary>
    public string? Host { get; set; }

    /// <summary>Gets or sets the TCP port of the network bridge.</summary>
    public int Port { get; set; }

    /// <summary>Gets or sets whether the interview makes the controller the wake-up destination of sleeping devices.</summary>
    public bool SetWakeUpDestination { get; set; } = true;

    /// <summary>Gets or sets whether the interview adds the controller to a lifeline that misses it.</summary>
    public bool ConfigureLifeline { get; set; } = true;

    /// <summary>Gets whether the hub can connect with these values.</summary>
    public bool IsValid => IsNetworkBridge
        ? !string.IsNullOrWhiteSpace(Host) && Port is >= 1 and <= 65535
        : !string.IsNullOrWhiteSpace(PortName);

    /// <summary>Reads the connection of a hub.</summary>
    public static ZWaveConnectionModel From(ZWaveHub hub) => new()
    {
        IsNetworkBridge = string.IsNullOrWhiteSpace(hub.PortName) && !string.IsNullOrWhiteSpace(hub.Host),
        PortName = hub.PortName,
        Host = hub.Host,
        Port = hub.Port,
        SetWakeUpDestination = hub.SetWakeUpDestination,
        ConfigureLifeline = hub.ConfigureLifeline
    };

    /// <summary>Writes the connection to a hub; the kind of connection not chosen is cleared.</summary>
    public void ApplyTo(ZWaveHub hub)
    {
        hub.PortName = IsNetworkBridge ? null : PortName?.Trim();
        hub.Host = IsNetworkBridge ? Host?.Trim() : null;
        hub.Port = IsNetworkBridge ? Port : 0;
        hub.SetWakeUpDestination = SetWakeUpDestination;
        hub.ConfigureLifeline = ConfigureLifeline;
    }
}
