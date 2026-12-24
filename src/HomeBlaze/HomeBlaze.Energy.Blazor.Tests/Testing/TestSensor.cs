using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Devices.Energy;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Energy.Blazor.Tests.Testing;

/// <summary>A sensor with a small battery, which is none for the house.</summary>
[InterceptorSubject]
public partial class TestSensor : IBatteryState
{
    public partial decimal? BatteryLevel { get; set; }

    [State(Unit = StateUnit.Percent)]
    public partial decimal? Humidity { get; set; }
}
