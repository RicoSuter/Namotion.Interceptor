using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Devices.Energy;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Energy.Blazor.Tests.Testing;

/// <summary>A wallbox that only reports and takes no commands.</summary>
[InterceptorSubject]
public partial class PlainCharger : IVehicleChargerState, ITitleProvider
{
    public partial string? Title { get; set; }

    public partial bool? IsPluggedIn { get; set; }

    public partial bool? IsCharging { get; set; }

    public partial decimal? ChargingPower { get; set; }

    public partial decimal? MaximumChargingPower { get; set; }

    public partial decimal? ChargeLevel { get; set; }

    public int? ChargingPhases => null;

    public bool? IsPaused => null;

    public VehicleChargerControlStatus? ControlStatus => null;

    public bool? IsWaitingForPower => null;

    public DateTimeOffset? LastUpdated => null;
}
