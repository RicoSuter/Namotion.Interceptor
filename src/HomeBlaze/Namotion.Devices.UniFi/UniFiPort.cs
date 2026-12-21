using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using Namotion.Devices.UniFi.Model;
using Namotion.Interceptor.Attributes;

namespace Namotion.Devices.UniFi;

/// <summary>
/// One Ethernet port of a UniFi device, keyed by its port index.
/// </summary>
[InterceptorSubject]
public partial class UniFiPort : ITitleProvider, IIconProvider
{
    public UniFiPort(int index)
    {
        Index = index;
        State = null;
        Connector = null;
        Speed = null;
        MaximumSpeed = null;
        PoEStandard = null;
        PoEState = null;
        PoEPower = null;
    }

    [State(Position = 400)]
    public partial int Index { get; internal set; }

    /// <summary>
    /// The link state, null when the console reports none or one this version does not know.
    /// </summary>
    [State(Position = 401)]
    public partial UniFiPortState? State { get; internal set; }

    [State(Position = 402)]
    public partial UniFiPortConnector? Connector { get; internal set; }

    /// <summary>
    /// The negotiated link speed, in megabits per second, null while the port is not up.
    /// </summary>
    [State(Position = 403, Unit = StateUnit.MegabitPerSecond)]
    public partial int? Speed { get; internal set; }

    [State(Position = 404, Unit = StateUnit.MegabitPerSecond)]
    public partial int? MaximumSpeed { get; internal set; }

    [State(Position = 405)]
    [Category("PoE")]
    public partial string? PoEStandard { get; internal set; }

    [State(Position = 406)]
    [Category("PoE")]
    public partial UniFiPoEState? PoEState { get; internal set; }

    /// <summary>
    /// The power the port delivers over PoE, in watts, from the internal API; null when the internal API does not tell it.
    /// </summary>
    [State(Position = 407, Unit = StateUnit.Watt)]
    [Category("PoE")]
    public partial decimal? PoEPower { get; internal set; }

    [Derived]
    public string? Title => $"Port {Index}";

    public string IconName => "SettingsEthernet";

    internal void Update(PortInfo info)
    {
        State = info.State;
        Connector = info.Connector;
        Speed = info.Speed;
        MaximumSpeed = info.MaximumSpeed;
        PoEStandard = info.PoEStandard;
        PoEState = info.PoEState;
        PoEPower = info.PoEPower;
    }
}
