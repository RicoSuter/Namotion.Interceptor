using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Abstractions.Networking;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Energy.Tests.Testing.Graph;

/// <summary>A charger whose values come from a cloud that is polled.</summary>
[InterceptorSubject]
public partial class PolledCharger : IVehicleChargerState, IConnectionState
{
    public PolledCharger()
    {
        IsConnected = true;
        ControlStatus = VehicleChargerControlStatus.Available;
    }

    public partial bool IsConnected { get; set; }

    public partial DateTimeOffset? LastUpdated { get; set; }

    public partial bool? IsPluggedIn { get; set; }

    public partial bool? IsCharging { get; set; }

    public partial bool? IsWaitingForPower { get; set; }

    public partial bool? IsPaused { get; set; }

    public partial VehicleChargerControlStatus? ControlStatus { get; set; }

    public partial decimal? ChargingPower { get; set; }

    public partial decimal? MaximumChargingPower { get; set; }

    public partial decimal? ChargeLevel { get; set; }

    public partial int? ChargingPhases { get; set; }
}
