using HomeBlaze.Abstractions.Devices.Energy;

namespace HomeBlaze.Energy.Tests.Testing.Graph;

/// <summary>The real state of a <see cref="SteerableCharger"/>.</summary>
public sealed record ChargerSituation
{
    public bool IsPaused { get; init; }

    public int Current { get; init; } = 16;

    public bool IsPluggedIn { get; init; } = true;

    /// <summary>Whether the car draws power when it can.</summary>
    public bool WantsPower { get; init; } = true;

    /// <summary>Null for a charger that does not tell its state.</summary>
    public VehicleChargerControlStatus? Status { get; init; } = VehicleChargerControlStatus.Available;

    /// <summary>Whether the installation leaves no power for the charger.</summary>
    public bool IsWaitingForPower { get; init; }

    /// <summary>The most that the car draws in W.</summary>
    public decimal MaximumCarPower { get; init; } = 22_000m;

    /// <summary>The power in W that the car draws on three phases.</summary>
    public decimal Power => IsPluggedIn && !IsPaused && WantsPower ? Math.Min(Current * 690m, MaximumCarPower) : 0m;

    /// <summary>Whether the cloud has no connection to the charger.</summary>
    public bool IsOffline { get; init; }
}
