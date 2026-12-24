using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.E2E.Tests.Models;

/// <summary>
/// The grid meter of a house in which the sun does what a test wants, so that the result does not depend on the time of the day.
/// </summary>
[InterceptorSubject]
public partial class GridMeterSubject : ILastUpdatedProvider
{
    /// <summary>The power in W that the house buys, below 0 while it sells.</summary>
    [State(Unit = StateUnit.Watt)]
    public partial decimal? MeasuredPower { get; set; }

    public partial DateTimeOffset? LastUpdated { get; set; }
}
