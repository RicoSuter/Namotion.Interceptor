using HomeBlaze.Energy.Blazor.Texts;
using HomeBlaze.Energy.Results;

namespace HomeBlaze.Energy.Blazor.Savings;

/// <summary>
/// The answer to the question what the owner would save.
/// </summary>
/// <param name="Kind">Whether it is a saving at all.</param>
/// <param name="Saving">The saving in the currency, which already contains the energy that the battery and the cars have less in the end.</param>
/// <param name="SavingPerDay">The average per day, null for less than one day.</param>
/// <param name="CostWithoutManager">The cost when every car charges at once.</param>
/// <param name="CostWithManager">The cost with the energy manager, with everything that the saving contains, so both differ by the saving.</param>
/// <param name="BoughtWithManager">What the electricity costs with the energy manager, less what was sold.</param>
/// <param name="BatteryCost">What has to be paid for the energy that the battery has less in the end, below zero when it has more.</param>
/// <param name="MissingEnergyCost">What has to be paid for the energy that the cars did not get.</param>
/// <param name="CoveredDays">The number of days that the results are from, with their parts.</param>
/// <param name="HasFewDays">Whether there are so few days that the saving says little.</param>
/// <param name="HasOneSeason">Whether all days are in the same three months of the year from December, March, June or September on, so that the rest of the year is not known.</param>
internal sealed record SavingSummary(
    SavingKind Kind,
    decimal Saving,
    decimal? SavingPerDay,
    decimal CostWithoutManager,
    decimal CostWithManager,
    decimal BoughtWithManager,
    decimal BatteryCost,
    decimal MissingEnergyCost,
    decimal CoveredDays,
    bool HasFewDays,
    bool HasOneSeason)
{
    private const decimal NearlyAllShare = 0.95m;

    private const decimal AboutZeroShare = 0.01m;
    private const decimal MinimumDays = 7m;

    /// <summary>The number of these days in which the energy manager really controlled the cars, with their parts.</summary>
    public decimal ControlledDays { get; private init; }

    /// <summary>Whether it controlled them in nearly the whole time, so that the saving is no simulated one.</summary>
    public bool IsReal => ControlledDays > 0m && ControlledDays >= NearlyAllShare * CoveredDays;

    /// <summary>Creates the summary of the results. All amounts are rounded as they are shown, and then added up, so that they fit together.</summary>
    /// <param name="results">The results.</param>
    /// <param name="currency">The currency of the amounts, see <see cref="CurrencyText"/>.</param>
    public static SavingSummary Create(SimulationComparison results, string? currency)
    {
        var without = EnergyFormat.RoundMoney(results.WithoutManager.Cost, currency);
        var bought = EnergyFormat.RoundMoney(results.WithManager.Cost, currency);
        var battery = EnergyFormat.RoundMoney(-results.BatteryValue, currency);
        var missing = EnergyFormat.RoundMoney(results.MissingEnergyValue, currency);
        var with = bought + battery + missing;
        var coveredDays = results.CoveredShare * (decimal)(results.To - results.From).TotalDays;
        return new SavingSummary(
            GetKind(without - with, without),
            without - with,
            coveredDays >= 1m ? (without - with) / coveredDays : null,
            without,
            with,
            bought,
            battery,
            missing,
            coveredDays,
            coveredDays < MinimumDays,
            results.Days.Select(day => day.Date.Month % 12 / 3).Distinct().Count() == 1)
        {
            ControlledDays = Math.Min(coveredDays, results.ActivePeriods.Sum(period => (decimal)(period.To - period.From).TotalDays))
        };
    }

    private static SavingKind GetKind(decimal saving, decimal cost)
    {
        if (Math.Abs(saving) <= Math.Abs(cost) * AboutZeroShare)
        {
            return SavingKind.AboutZero;
        }

        return saving > 0m ? SavingKind.Saves : SavingKind.CostsMore;
    }
}
