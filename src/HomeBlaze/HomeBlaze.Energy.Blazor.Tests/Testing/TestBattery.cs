using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Devices.Energy;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Energy.Blazor.Tests.Testing;

/// <summary>A house battery.</summary>
[InterceptorSubject]
public partial class TestBattery : IBatteryState, ITitleProvider
{
    public partial string? Title { get; set; }

    public partial decimal? BatteryLevel { get; set; }

    [State(Unit = StateUnit.Watt)]
    public partial decimal? Power { get; set; }
}
