using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Energy.Tests.Testing.Graph;

/// <summary>A meter that calculates its power from the ones of other devices and its settings.</summary>
[InterceptorSubject]
public partial class CalculatedMeter
{
    public CalculatedMeter()
    {
        Factor = 1m;
        Devices = [];
    }

    [Configuration]
    [State]
    public partial decimal Factor { get; set; }

    [State]
    public partial PolledDevice[] Devices { get; set; }

    [Derived]
    [State(Unit = StateUnit.Watt)]
    public decimal? Power => Devices.Sum(device => device.Meter.Power) * Factor;

    [Derived]
    [State(Unit = StateUnit.Watt)]
    public decimal? PowerWhileConnected => Devices.Sum(device => device.IsConnected ? device.Meter.Power : null);

    [Derived]
    [State(Unit = StateUnit.Watt)]
    public decimal? FirstPowerOrNothing => Devices is [{ IsConnected: true } first, ..] ? first.Meter.Power : null;

    [Derived]
    [State(Unit = StateUnit.Watt)]
    public decimal? FirstPowerOrZero => Devices is [{ IsConnected: true } first, ..] ? first.Meter.Power : 0m;
}
