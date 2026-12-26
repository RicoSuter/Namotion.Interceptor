using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Devices.Energy;
using Namotion.Devices.Matter.Clusters;
using Namotion.Interceptor.Attributes;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter.Capabilities;

/// <summary>
/// The battery of a Power Source cluster with the Battery feature: its level from BatPercentRemaining, and low when
/// BatChargeLevel is not Ok, else when the level is at most <see cref="IBatteryState.LowBatteryLevel"/>.
/// </summary>
[InterceptorSubject]
public partial class MatterBattery : IBatteryState, ITitleProvider, IIconProvider
{
    // Kept in a field: the cluster is attached under its endpoint's Clusters, not under the battery.
    private readonly PowerSourceCluster _cluster;

    internal MatterBattery(PowerSourceCluster cluster)
    {
        _cluster = cluster;
    }

    /// <inheritdoc />
    [Derived]
    public decimal? BatteryLevel => _cluster.BatPercentRemaining;

    /// <inheritdoc />
    [Derived]
    public bool? IsBatteryLow => (_cluster.BatChargeLevel, _cluster.BatPercentRemaining) switch
    {
        ({ } chargeLevel, _) => chargeLevel != PowerSource.BatChargeLevelEnum.Ok,
        (null, { } batteryLevel) => batteryLevel <= IBatteryState.LowBatteryLevel,
        _ => null
    };

    /// <inheritdoc />
    [Derived]
    public string? Title => "Battery";

    /// <inheritdoc />
    [Derived]
    public string IconName => IsBatteryLow == true ? "BatteryAlert" : "BatteryFull";

    /// <inheritdoc />
    [Derived]
    public string? IconColor => IsBatteryLow == true ? "Error" : null;

    /// <summary>Gets whether the battery shows the cluster.</summary>
    internal bool Shows(PowerSourceCluster cluster) => ReferenceEquals(_cluster, cluster);
}
