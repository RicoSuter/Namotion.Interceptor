using HomeBlaze.Energy.Simulation.House;

namespace HomeBlaze.Energy.Results.Accumulation;

/// <summary>
/// The sums of one load on a day, changed in place.
/// </summary>
internal struct LoadAccumulator
{
    private decimal _fromPv;
    private decimal _fromBattery;
    private decimal _fromGrid;
    private decimal _missingEnergy;

    public void Add(in LoadStep step)
    {
        _fromPv += step.Energy.FromPv;
        _fromBattery += step.Energy.FromBattery;
        _fromGrid += step.Energy.FromGrid;
    }

    public void AddMissingEnergy(decimal energy) => _missingEnergy += energy;

    public readonly LoadTotals CreateTotals(string loadId) =>
        new(loadId, new EnergySplit(_fromPv, _fromBattery, _fromGrid), _missingEnergy);
}
