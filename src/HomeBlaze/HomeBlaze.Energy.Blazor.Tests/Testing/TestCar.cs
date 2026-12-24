using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Devices.Vehicles;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Energy.Blazor.Tests.Testing;

[InterceptorSubject]
public partial class TestCar : IVehicleChargingState, IVehicleBatteryCapacityState, ILastUpdatedProvider, ITitleProvider
{
    public partial string? Title { get; set; }

    public partial bool? IsPluggedIn { get; set; }

    public partial bool? IsCharging { get; set; }

    public bool? IsWaitingForPower => null;

    public partial decimal? ChargingPower { get; set; }

    public partial decimal? MaximumChargingPower { get; set; }

    public partial decimal? BatteryLevel { get; set; }

    public partial decimal? ChargeLimit { get; set; }

    public partial TimeSpan? RemainingChargingTime { get; set; }

    public partial decimal? Range { get; set; }

    public partial decimal? EstimatedBatteryCapacity { get; set; }

    public partial DateTimeOffset? LastUpdated { get; set; }

    /// <summary>Reports a level, as measured at a time.</summary>
    public void Report(decimal level, DateTimeOffset measuredAt)
    {
        using (SubjectChangeContext.WithChangedTimestamp(measuredAt))
        {
            BatteryLevel = level;
        }

        LastUpdated = measuredAt;
    }
}
