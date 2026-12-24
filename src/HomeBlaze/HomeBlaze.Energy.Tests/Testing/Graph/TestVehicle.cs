using HomeBlaze.Abstractions.Devices.Vehicles;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Energy.Tests.Testing.Graph;

[InterceptorSubject]
public partial class TestVehicle : IVehicleChargingState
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
}
