using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Energy.Tests.Testing.Graph;

/// <summary>A device with all kinds of values that a path can lead to.</summary>
[InterceptorSubject]
public partial class TestMeter
{
    [State(Unit = StateUnit.Watt)]
    public partial decimal? Power { get; set; }

    [State(Unit = StateUnit.Watt)]
    public partial decimal? BatteryPower { get; set; }

    [State(Unit = StateUnit.Percent)]
    public partial decimal? BatteryLevel { get; set; }

    [State(Unit = StateUnit.Kilowatt)]
    public partial decimal? PowerInKilowatts { get; set; }

    [State]
    public partial string? Name { get; set; }

    [State(Unit = StateUnit.Watt, IsHistorized = false)]
    public partial decimal? UnrecordedPower { get; set; }
}
