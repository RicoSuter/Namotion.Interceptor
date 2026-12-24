using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Sensors;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Energy.Blazor.Tests.Testing;

/// <summary>A power meter with other values that a path can lead to by mistake. With exported energy it can be a grid meter.</summary>
[InterceptorSubject]
public partial class TestMeter : IPowerMeter, ITitleProvider
{
    public partial string? Title { get; set; }

    public partial decimal? MeasuredPower { get; set; }

    public partial decimal? TotalImportedEnergy { get; set; }

    public partial decimal? TotalExportedEnergy { get; set; }

    [State(Unit = StateUnit.Watt, IsHistorized = false)]
    public partial decimal? UnrecordedPower { get; set; }

    [State(Unit = StateUnit.Watt)]
    public partial decimal? RatedPower { get; set; }

    [State]
    public partial int? EvictedCount { get; set; }

    [State]
    public partial string? Serial { get; set; }

    [State]
    public partial double? Reading { get; set; }
}
