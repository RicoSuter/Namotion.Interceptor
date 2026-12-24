using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Loads.Chargers;

/// <summary>
/// Creates the power models of a real charger, with the phases that its car uses.
/// </summary>
/// <param name="load">The load with the configuration.</param>
internal sealed class ChargerPowerModels(ChargerLoad load)
{
    private volatile int _carPhases;

    /// <summary>
    /// Creates the powers that the manager may ask for, or returns null with invalid settings.
    /// </summary>
    /// <param name="charger">The charger.</param>
    /// <param name="ownerCurrent">The maximum current in A that its owner has set, or null when it is not known.</param>
    public ContinuousPowerModel? Create(IVehicleChargerState charger, int? ownerCurrent)
    {
        var limits = load.UpdateLimits(charger);
        return Create(charger, limits, load.MaximumCurrent ?? ownerCurrent ?? load.GetMaximumCurrent(limits));
    }

    /// <summary>
    /// Creates the powers up to a current in A, or returns null when it is too low.
    /// </summary>
    public ContinuousPowerModel? Create(IVehicleChargerState charger, ChargerLimits limits, decimal current)
    {
        // Whole amperes at most, and never more than the charger accepts, unlike in a simulation, where no charger rejects it.
        var maximumCurrent = decimal.Floor(Math.Min(current, limits.MaximumCurrent ?? decimal.MaxValue));
        var minimumCurrent = decimal.Ceiling(limits.LowestCurrent);
        var phases = GetPhases(charger);
        if (phases is not (1 or 3) || maximumCurrent < minimumCurrent)
        {
            return null;
        }

        var step = load.Voltage * phases;
        return new ContinuousPowerModel(minimumCurrent * step, maximumCurrent * step, step, phases);
    }

    /// <summary>
    /// Gets the current in A for a power in W. The commands limit it to the current of the owner.
    /// </summary>
    public int GetCurrent(IVehicleChargerState charger, decimal power)
    {
        var model = Create(charger, ownerCurrent: null) ?? throw new InvalidOperationException("The settings of the load are invalid.");
        return (int)(model.RoundDown(power) / model.Resolution);
    }

    /// <summary>
    /// Takes what was observed from the instance that this one replaces.
    /// </summary>
    public void CopyStateFrom(ChargerPowerModels other) => _carPhases = other._carPhases;

    // Those of the last car say nothing about the next one: with too few phases it would draw more than it may. Two count as three for the same reason.
    private int GetPhases(IVehicleChargerState charger)
    {
        if (charger.IsPluggedIn == false)
        {
            _carPhases = 0;
        }
        else if (charger.ChargingPhases is { } phases)
        {
            _carPhases = phases == 1 ? 1 : 3;
        }

        return _carPhases > 0 ? _carPhases : load.Phases;
    }
}
