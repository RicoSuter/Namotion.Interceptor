using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Devices.Vehicles;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Tracking;

namespace HomeBlaze.Energy.Tests.Testing.Graph;

/// <summary>A car that also says when it has reported, as one with a good connection.</summary>
[InterceptorSubject]
public partial class TestReportingVehicle : IVehicleChargingState, ILastUpdatedProvider
{
    public partial bool? IsPluggedIn { get; set; }

    public partial bool? IsCharging { get; set; }

    public partial bool? IsWaitingForPower { get; set; }

    public partial decimal? ChargingPower { get; set; }

    public partial decimal? MaximumChargingPower { get; set; }

    public partial decimal? BatteryLevel { get; set; }

    public partial decimal? ChargeLimit { get; set; }

    public partial TimeSpan? RemainingChargingTime { get; set; }

    public partial decimal? Range { get; set; }

    public partial DateTimeOffset? LastUpdated { get; set; }

    /// <summary>Reports a level and the plug, as measured at a time.</summary>
    public void Report(decimal? level, DateTimeOffset measuredAt, bool? isPluggedIn = true)
    {
        using (SubjectChangeContext.WithChangedTimestamp(measuredAt))
        {
            (BatteryLevel, IsPluggedIn) = (level, isPluggedIn);
        }

        LastUpdated = measuredAt;
    }
}
