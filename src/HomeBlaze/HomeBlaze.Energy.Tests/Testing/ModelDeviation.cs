using HomeBlaze.Energy.Results;

namespace HomeBlaze.Energy.Tests.Testing;

/// <summary>
/// How far the simulation of the real house, <see cref="DayResult.Reference"/>, is from what really happened, each as a share of the real value. The cost is
/// corrected by what the simulated battery stores more at the end.
/// </summary>
internal sealed record ModelDeviation(decimal ImportedEnergy, decimal ExportedEnergy, decimal Cost)
{
    public static ModelDeviation Create(SimulationComparison results)
    {
        decimal Sum(Func<EnergyTotals, decimal> get) => results.Days.Sum(day => get(day.Reference));
        decimal Compare(decimal real, decimal simulated) => real == 0m ? simulated : (simulated - real) / Math.Abs(real);
        var battery = EnergyCost.Calculate(Sum(totals => totals.BatteryChange) - results.Real.BatteryChange, results.AverageImportPrice);
        return new ModelDeviation(
            Compare(results.Real.ImportedEnergy, Sum(totals => totals.ImportedEnergy)),
            Compare(results.Real.ExportedEnergy, Sum(totals => totals.ExportedEnergy)),
            Compare(results.Real.Cost, Sum(totals => totals.Cost) - battery));
    }
}
