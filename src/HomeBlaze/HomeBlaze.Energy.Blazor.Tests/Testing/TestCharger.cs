using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Abstractions.Networking;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Energy.Blazor.Tests.Testing;

/// <summary>A charger that keeps its last values while it is not connected, as one behind a cloud does that cannot be asked.</summary>
[InterceptorSubject]
public partial class TestCharger :
    IVehicleChargerState, IVehicleChargerCurrentLimitState, IVehicleChargerController, IVehicleChargerCurrentLimitController,
    IConnectionState, ITitleProvider
{
    public TestCharger()
    {
        IsConnected = true;
    }

    public partial bool IsConnected { get; set; }

    public partial string? Title { get; set; }

    public partial bool? IsPluggedIn { get; set; }

    public partial bool? IsCharging { get; set; }

    public partial bool? IsWaitingForPower { get; set; }

    public partial decimal? ChargingPower { get; set; }

    public partial decimal? MaximumChargingPower { get; set; }

    public partial decimal? ChargeLevel { get; set; }

    public partial int? ChargingPhases { get; set; }

    public partial decimal? ChargingCurrentLimit { get; set; }

    public partial decimal? MaximumChargingCurrentLimit { get; set; }

    public partial decimal? MinimumChargingCurrentLimit { get; set; }

    public partial bool? IsPaused { get; set; }

    public partial VehicleChargerControlStatus? ControlStatus { get; set; }

    public partial DateTimeOffset? LastUpdated { get; set; }

    // Nothing controls it in these tests.
    public Task PauseChargingAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task ResumeChargingAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task SetChargingCurrentLimitAsync(decimal amperes, CancellationToken cancellationToken) => throw new NotSupportedException();
}
