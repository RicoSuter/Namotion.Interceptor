using HomeBlaze.Abstractions.Devices.Energy;

namespace HomeBlaze.Energy.Loads.Chargers;

/// <summary>
/// The last phases and what a charger said that it can offer, because it can report none while it is offline or without a car.
/// </summary>
/// <param name="Phases">The number of phases, 1 or 3, or null when never reported.</param>
/// <param name="MaximumCurrent">The most current that the installation allows per phase in A, or null when never reported.</param>
/// <param name="MinimumCurrent">The lowest current that the charger can offer per phase in A, or null when never reported.</param>
internal sealed record ChargerLimits(int? Phases, decimal? MaximumCurrent, decimal? MinimumCurrent)
{
    /// <summary>
    /// The lowest current in A that the charger can offer, or that of the standard while it is not known.
    /// </summary>
    public decimal LowestCurrent => MinimumCurrent ?? ChargerLoad.StandardMinimumCurrent;

    /// <summary>
    /// Takes what the charger reports now and keeps the rest.
    /// </summary>
    public ChargerLimits Update(IVehicleChargerState? charger)
    {
        var limits = charger as IVehicleChargerCurrentLimitState;
        return new ChargerLimits(
            charger?.ChargingPhases is (1 or 3) and var phases ? phases : Phases,
            limits?.MaximumChargingCurrentLimit is >= ChargerLoad.StandardMinimumCurrent and var maximum ? maximum : MaximumCurrent,
            ChargerLoad.FindMinimumCurrent(limits) ?? MinimumCurrent);
    }
}
