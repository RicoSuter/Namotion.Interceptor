namespace HomeBlaze.Energy.Tests.Testing.Live;

/// <summary>A <see cref="LiveHouse"/> with one or two equal cars at a cable with 16 A.</summary>
internal sealed record LiveHouseOptions(Func<TimeSpan, decimal> Production)
{
    /// <summary>When the grid meter stops to change in minutes.</summary>
    public double GridFreezesAt { get; init; } = 1000;

    /// <summary>What the grid meter shows in W when it has stopped, or null for what it showed last.</summary>
    public int? FrozenGridPower { get; init; }

    /// <summary>The most in W that the consumption of the house differs from its average.</summary>
    public int Noise { get; init; } = 5;

    /// <summary>The steps in W that the grid meter reports.</summary>
    public int MeterResolution { get; init; } = 1;

    public int CarCount { get; init; } = 1;

    /// <summary>The phases of the cars, 1 or 3.</summary>
    public int Phases { get; init; } = 3;

    /// <summary>When the first charger is polled in seconds, every 90 s. The second one is polled at every distance from it.</summary>
    public int PollingOffset { get; init; }

    public bool HasBattery { get; init; } = true;

    /// <summary>The most in W that the house battery balances.</summary>
    public int BatteryPower { get; init; }

    /// <summary>The level of the house battery, 1 for a full and 0.05 for an empty one.</summary>
    public double BatteryLevel { get; init; } = 0.6;

    /// <summary>The level down to which the house battery discharges.</summary>
    public double BatteryReserve { get; init; } = 0.05;

    /// <summary>The power in W that the house battery gives while it rests.</summary>
    public int BatteryRestPower { get; init; }

    /// <summary>The most in W that this power changes.</summary>
    public int BatteryRestNoise { get; init; }

    public LiveHouse Create() => new([.. new[] { PollingOffset, 7 * PollingOffset + 35 }.Take(CarCount).Select(CreateCar)])
    {
        Production = Production,
        GridFreezesAt = TimeSpan.FromMinutes(GridFreezesAt),
        FrozenGridPower = FrozenGridPower,
        Noise = Noise,
        MeterResolution = MeterResolution,
        HasBattery = HasBattery,
        MaximumBatteryPower = BatteryPower,
        BatteryLevel = (decimal)BatteryLevel,
        BatteryReserve = (decimal)BatteryReserve,
        BatteryRestPower = BatteryRestPower,
        BatteryRestNoise = BatteryRestNoise,
        CircuitCurrent = 16m
    };

    private LiveCar CreateCar(int offset, int index) => new($"Car{index}")
    {
        PowerModel = Phases == 1 ? AllocationScenario.OnePhaseModel : AllocationScenario.ThreePhaseModel,
        PollingOffset = TimeSpan.FromSeconds(offset % LiveCar.PollingInterval.TotalSeconds)
    };
}
