using System.Collections.Immutable;

namespace HomeBlaze.Energy.Results;

/// <summary>
/// The sums of a house in a period, over the covered time only.
/// </summary>
/// <param name="ImportedEnergy">Energy in Wh from the grid.</param>
/// <param name="ExportedEnergy">Energy in Wh into the grid.</param>
/// <param name="Cost">What the imported energy costs minus what the exported energy earns, in the currency of the tariff and not rounded.</param>
/// <param name="PvEnergy">Energy in Wh that the PV produced.</param>
/// <param name="BatteryChange">Energy in Wh that the battery stores at the end more than at the start, below 0 when it is less. Time that is not covered is left out.</param>
/// <param name="Loads">The sums per load, in the order of the loads in the options.</param>
public sealed record EnergyTotals(
    decimal ImportedEnergy,
    decimal ExportedEnergy,
    decimal Cost,
    decimal PvEnergy,
    decimal BatteryChange,
    ImmutableArray<LoadTotals> Loads)
{
    /// <summary>
    /// Share from 0 to 1 of the PV energy that was not exported, null without PV energy.
    /// </summary>
    public decimal? SelfConsumption => PvEnergy > 0m ? Math.Max(0m, PvEnergy - ExportedEnergy) / PvEnergy : null;

    /// <summary>
    /// The <see cref="LoadTotals.MissingEnergy"/> in Wh of all loads.
    /// </summary>
    public decimal MissingEnergy => Loads.Sum(load => load.MissingEnergy);
}
