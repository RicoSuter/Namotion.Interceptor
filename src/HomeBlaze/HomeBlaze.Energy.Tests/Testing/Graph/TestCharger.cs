using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Devices.Energy;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Energy.Tests.Testing.Graph;

[InterceptorSubject]
public partial class TestCharger : IVehicleChargerState, IVehicleChargerCurrentLimitState
{
    public partial DateTimeOffset? LastUpdated { get; set; }

    public partial bool? IsPluggedIn { get; set; }

    public partial bool? IsCharging { get; set; }

    public partial bool? IsWaitingForPower { get; set; }

    public partial decimal? ChargingPower { get; set; }

    public partial decimal? MaximumChargingPower { get; set; }

    public partial decimal? ChargeLevel { get; set; }

    public partial bool? IsPaused { get; set; }

    public partial VehicleChargerControlStatus? ControlStatus { get; set; }

    public partial int? ChargingPhases { get; set; }

    public partial decimal? ChargingCurrentLimit { get; set; }

    public partial decimal? MaximumChargingCurrentLimit { get; set; }

    public partial decimal? MinimumChargingCurrentLimit { get; set; }
}
