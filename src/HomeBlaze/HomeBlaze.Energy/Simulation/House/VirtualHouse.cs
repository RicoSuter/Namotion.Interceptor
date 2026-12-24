namespace HomeBlaze.Energy.Simulation.House;

/// <summary>
/// A house with PV, a self-consumption battery and a grid connection that is stepped through time. Immutable, every step returns the new house.
/// </summary>
public readonly struct VirtualHouse
{
    private readonly BatteryModel? _battery;

    /// <summary>
    /// Creates a house.
    /// </summary>
    /// <param name="batteryOptions">The battery, or null for a house without one.</param>
    /// <param name="initialBatteryLevel">Level from 0 to 1 at the start, without effect when there is no battery.</param>
    public VirtualHouse(BatteryOptions? batteryOptions, decimal initialBatteryLevel)
    {
        if (initialBatteryLevel is < 0m or > 1m)
        {
            throw new ArgumentOutOfRangeException(nameof(initialBatteryLevel), initialBatteryLevel, "The level must be from 0 to 1.");
        }

        if (batteryOptions is not null)
        {
            _battery = new BatteryModel(batteryOptions, initialBatteryLevel * batteryOptions.Capacity);
        }
    }

    /// <summary>
    /// Level from 0 to 1 of the battery, 0 without a battery.
    /// </summary>
    public decimal BatteryLevel => _battery?.Level ?? 0m;

    private VirtualHouse(BatteryModel? battery) => _battery = battery;

    /// <summary>
    /// Advances the house by one step. The grid power is the rest that PV and battery leave, so the flows always balance.
    /// </summary>
    /// <param name="pvPower">Power in W that the PV produces, from 0.</param>
    /// <param name="loadPower">Power in W that the house consumes, from 0.</param>
    /// <param name="duration">The length of the step, above 0.</param>
    /// <param name="step">The flows of the step.</param>
    /// <returns>The house after the step.</returns>
    public VirtualHouse Step(decimal pvPower, decimal loadPower, TimeSpan duration, out HouseStep step)
    {
        if (pvPower < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(pvPower), pvPower, "The power must not be below 0.");
        }

        if (loadPower < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(loadPower), loadPower, "The power must not be below 0.");
        }

        if (duration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(duration), duration, "The duration must be above 0.");
        }

        var batteryPower = 0m;
        var next = _battery;
        if (_battery is { } battery)
        {
            next = battery.Step(pvPower - loadPower, duration, out batteryPower);

            // A power with 28 significant digits would make the sum below round, so the balance would be off by the last digit. Towards zero,
            // because a battery that charges with more than the surplus would charge from the grid.
            batteryPower = Math.Round(batteryPower, 10, MidpointRounding.ToZero);
        }

        var result = new VirtualHouse(next);
        step = new HouseStep(loadPower - pvPower - batteryPower, batteryPower, result.BatteryLevel, pvPower, loadPower);
        return result;
    }
}
