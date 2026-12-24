using HomeBlaze.Energy.Results;

namespace HomeBlaze.Energy.Blazor.Reliability;

/// <summary>What a house bought from and sold to the grid.</summary>
/// <param name="ImportedEnergy">Energy in Wh from the grid.</param>
/// <param name="ExportedEnergy">Energy in Wh into the grid.</param>
/// <param name="Cost">What it paid for both together.</param>
internal sealed record GridTotals(decimal ImportedEnergy, decimal ExportedEnergy, decimal Cost)
{
    /// <summary>Adds the totals of several days.</summary>
    public static GridTotals Create(IEnumerable<EnergyTotals> days) => days.Aggregate(
        new GridTotals(0m, 0m, 0m),
        (sum, day) => new GridTotals(sum.ImportedEnergy + day.ImportedEnergy, sum.ExportedEnergy + day.ExportedEnergy, sum.Cost + day.Cost));
}
