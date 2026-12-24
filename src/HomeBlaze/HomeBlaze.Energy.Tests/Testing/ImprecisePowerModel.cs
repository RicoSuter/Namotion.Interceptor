using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Tests.Testing;

/// <summary>
/// A model with steps of 500 W from 1000 to 3000 W whose rounding is off by up to 10 W, so rounding a supported power down returns the step below.
/// Throws when it is asked so often that the allocation must be in an endless loop.
/// </summary>
internal sealed record ImprecisePowerModel() : LoadPowerModel(1)
{
    private int _calls;

    public override decimal MinimumPower => 1000m;

    public override decimal MaximumPower => 3000m;

    public override decimal RoundDown(decimal power) => Round(Math.Floor((power - 10m) / 500m));

    public override decimal RoundUp(decimal power) => Round(Math.Ceiling((power - 10m) / 500m));

    private decimal Round(decimal step) => ++_calls <= 1000
        ? Math.Clamp(step * 500m, MinimumPower, MaximumPower)
        : throw new InvalidOperationException("The allocation does not end.");
}
