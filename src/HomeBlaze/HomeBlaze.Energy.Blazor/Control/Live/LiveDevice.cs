using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Chargers;
using HomeBlaze.Services;

namespace HomeBlaze.Energy.Blazor.Control.Live;

/// <summary>
/// What the device of a load reports now. While it cannot be reached, its last values are left out.
/// </summary>
/// <param name="IsFound">Whether it is there at all.</param>
/// <param name="IsPluggedIn">Whether a car is plugged in, or null while it cannot be reached.</param>
/// <param name="Power">The power in W that it draws, or null when it does not report it.</param>
internal sealed record LiveDevice(bool IsFound, bool? IsPluggedIn, decimal? Power)
{
    private static readonly LiveDevice Missing = new(IsFound: false, IsPluggedIn: null, Power: null);
    private static readonly LiveDevice Unreachable = Missing with { IsFound = true };

    /// <summary>Whether the device is there but cannot be reached.</summary>
    public bool IsUnreachable => this is { IsFound: true, IsPluggedIn: null };

    /// <summary>Whether a wallbox reports that it is paused, whoever has done this.</summary>
    public bool IsPaused { get; init; }

    /// <summary>Whether the device draws more than its standby.</summary>
    public bool IsCharging => Power >= Texts.EnergyFormat.SmallestPower;

    /// <summary>Reads the device of a load.</summary>
    public static LiveDevice Read(EnergyManager manager, FlexibleLoadAdapter load, SubjectPathResolver resolver, DateTimeOffset now)
    {
        var path = (load as ChargerLoad)?.ChargerPath;
        return string.IsNullOrWhiteSpace(path) ? Missing : resolver.ResolveSubject(path, PathStyle.Canonical, manager) switch
        {
            IVehicleChargerState when ChargerConnection.IsReachable(load, now) == false => Unreachable,
            IVehicleChargerState charger => new LiveDevice(IsFound: true, charger.IsPluggedIn, charger.ChargingPower) { IsPaused = charger.IsPaused == true },
            _ => Missing
        };
    }
}
