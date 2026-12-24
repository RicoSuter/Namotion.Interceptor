using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Devices.Energy;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Samples;

/// <summary>
/// The battery of a <see cref="SimulatedHouse"/>. It stores what the PV produces too much and supplies the house later, never from or to the grid.
/// </summary>
[DisplayName("Simulated battery")]
[SubjectIcon("BatteryChargingFull")]
[ExcludeFromCreation]
[InterceptorSubject]
public partial class SimulatedBattery : IBatteryState, ITitleProvider, IIconProvider
{
    /// <inheritdoc />
    public string? Title => "Battery";

    /// <inheritdoc />
    public string? IconName => "BatteryChargingFull";

    /// <inheritdoc />
    public partial decimal? BatteryLevel { get; internal set; }

    /// <summary>
    /// Null, because the battery is discharged to its reserve by design.
    /// </summary>
    public bool? IsBatteryLow => null;

    /// <summary>
    /// The power in W, above 0 while the battery supplies the house and below 0 while it charges.
    /// </summary>
    [State(Unit = StateUnit.Watt, Position = 300)]
    public partial decimal? Power { get; internal set; }
}
