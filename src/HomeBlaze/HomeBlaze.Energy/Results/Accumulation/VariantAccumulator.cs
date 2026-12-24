using System.Collections.Immutable;
using HomeBlaze.Energy.Simulation.House;

namespace HomeBlaze.Energy.Results.Accumulation;

/// <summary>
/// The sums of one variant on a day.
/// </summary>
internal sealed class VariantAccumulator
{
    private readonly LoadAccumulator[] _loads;
    private decimal _importedEnergy;
    private decimal _exportedEnergy;
    private decimal _cost;
    private decimal _pvEnergy;
    private decimal _batteryChange;

    public VariantAccumulator(int loadCount)
    {
        _loads = new LoadAccumulator[loadCount];
    }

    private VariantAccumulator(VariantAccumulator other)
    {
        _loads = [.. other._loads];
        _importedEnergy = other._importedEnergy;
        _exportedEnergy = other._exportedEnergy;
        _cost = other._cost;
        _pvEnergy = other._pvEnergy;
        _batteryChange = other._batteryChange;
    }

    public VariantAccumulator Clone() => new(this);

    /// <param name="flows">The flows of the step.</param>
    /// <param name="step">The step.</param>
    /// <param name="batteryChange">Energy in Wh by which the stored energy of the battery changed.</param>
    public void AddFlows(in HouseStep flows, in CoveredStep step, decimal batteryChange)
    {
        var gridEnergy = flows.GridPower * step.Duration.Ticks / TimeSpan.TicksPerHour;
        if (gridEnergy > 0m)
        {
            _importedEnergy += gridEnergy;
            _cost += EnergyCost.Calculate(gridEnergy, step.Price.Import);
        }
        else
        {
            _exportedEnergy -= gridEnergy;
            _cost += EnergyCost.Calculate(gridEnergy, step.Price.Export);
        }

        _pvEnergy += flows.PvPower * step.Duration.Ticks / TimeSpan.TicksPerHour;
        _batteryChange += batteryChange;
    }

    public void AddLoad(int loadIndex, in LoadStep step) => _loads[loadIndex].Add(step);

    public void AddMissingEnergy(int loadIndex, decimal energy) => _loads[loadIndex].AddMissingEnergy(energy);

    public EnergyTotals CreateTotals(ImmutableArray<string> loadIds) => new(
        _importedEnergy,
        _exportedEnergy,
        _cost,
        _pvEnergy,
        _batteryChange,
        [.. _loads.Select((load, index) => load.CreateTotals(loadIds[index]))]);
}
