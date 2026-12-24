using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Tests.Testing;

/// <summary>
/// A model that counts how often the allocation rounds a power, which shows how many rounds the sharing takes.
/// </summary>
internal sealed record CountingPowerModel(LoadPowerModel Model) : LoadPowerModel(Model.Phases)
{
    public int Calls { get; private set; }

    public override decimal MinimumPower => Model.MinimumPower;

    public override decimal MaximumPower => Model.MaximumPower;

    public override decimal RoundDown(decimal power)
    {
        Calls++;
        return Model.RoundDown(power);
    }

    public override decimal RoundUp(decimal power)
    {
        Calls++;
        return Model.RoundUp(power);
    }
}
