using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Simulation.Recording.Sources;

namespace HomeBlaze.Energy.Tests.Testing;

/// <summary>
/// Records two days with everything that happens in a real recording, much more often than in reality.
/// </summary>
internal static class RandomDays
{
    public const int StepCount = 2 * 2880;

    public static readonly DateTimeOffset Start = new(2026, 6, 15, 0, 0, 0, TimeSpan.Zero);

    public static readonly RecordedSources Sources = new(
        [new("/Grid", false)], [new("/Production", false)], true, [new("Battery 1", "/Battery/Power", false, "/Battery/Level", 10m)],
        [
            new("First", "/First/Power", "/First/IsPluggedIn", TimeSpan.FromMinutes(2)),
            new("Second", "/Second/Power", "/Second/IsPluggedIn", TimeSpan.FromSeconds(45))
        ]);

    /// <summary>The same house with the cars of <see cref="RecordVehicles"/>. The first charger has two cars, and the second one shares one of them.</summary>
    public static readonly RecordedSources SourcesWithVehicles = new(
        Sources.Grid, Sources.Production, Sources.ProductionIncludesBattery, Sources.Batteries,
        [.. Sources.Chargers.Select(charger => charger with { PhasesPath = $"/{charger.Id}/Phases" })])
    {
        Vehicles = [CreateVehicle("First", "Small"), CreateVehicle("First", "Large"), CreateVehicle("Second", "Large")]
    };

    /// <summary>The same house with what <see cref="RecordControl"/> records.</summary>
    public static readonly RecordedSources SourcesWithControl = new(
        Sources.Grid, Sources.Production, Sources.ProductionIncludesBattery, Sources.Batteries,
        [.. Sources.Chargers.Select(charger => charger with { Control = new($"/{charger.Id}/Mode", $"/{charger.Id}/Request", $"/{charger.Id}/Reason", $"/{charger.Id}/Control") })])
    {
        IsControllingPath = "/IsControlling",
        OtherManagers =
        [
            new("First", "/Other/IsControlling", "/First/OtherRequest", "/First/OtherReason", "/First/OtherControl"),
            new("Second", "/Other/IsControlling", "/Second/OtherRequest", "/Second/OtherReason", "/Second/OtherControl"),
            new("Second", "/Third/IsControlling", "/Second/ThirdRequest", null, null)
        ]
    };

    /// <param name="random">The source of the values.</param>
    /// <param name="meterInterval">The average time between two values of the grid and production meters. A car can only start when it is long.</param>
    public static RecordedHouse Record(Random random, TimeSpan meterInterval)
    {
        var house = new RecordedHouse(Start.AddHours(-1), At(StepCount).AddHours(1));
        RecordRandomly(random, meterInterval / 3, time => house.Record("/Grid", time, random.Next(400) == 0 ? null : random.Next(-5_000, 12_000)));
        RecordRandomly(random, meterInterval, time => house.Record("/Production", time, random.Next(400) == 0 ? null : random.Next(0, 9_000)));

        // Often without power, and sometimes the level changes meanwhile.
        var level = 50;
        RecordRandomly(random, TimeSpan.FromMinutes(30), time => house.Record("/Battery/Power", time, random.Next(2) == 0 ? null : random.Next(-5_000, 5_000)));
        RecordRandomly(random, TimeSpan.FromMinutes(50), time =>
        {
            level = random.Next(50, 53);
            house.Record("/Battery/Level", time, random.Next(20) == 0 ? null : level / 100m);
        });

        foreach (var charger in Sources.Chargers)
        {
            RecordRandomly(random, TimeSpan.FromMinutes(45), time => RecordPlugChange(random, house, charger.IsPluggedInPath, time));
            RecordRandomly(random, TimeSpan.FromMinutes(20), time => RecordPowerChanges(random, house, charger.ChargingPowerPath, time));
        }

        return house;
    }

    /// <summary>Records what the cars and the phases of the chargers report.</summary>
    /// <param name="random">The source of the values.</param>
    /// <param name="house">The house.</param>
    /// <param name="changedFrom">From this time on, the cars report other levels than without it, at other times.</param>
    public static void RecordVehicles(Random random, RecordedHouse house, DateTimeOffset? changedFrom = null)
    {
        foreach (var vehicle in SourcesWithVehicles.Vehicles.DistinctBy(vehicle => vehicle.Name))
        {
            RecordLevels(random, house, vehicle.LevelPath, changedFrom);
            RecordRandomly(random, TimeSpan.FromHours(6), time =>
                house.Record(vehicle.ChargeLimitPath, time, random.Next(3) == 0 ? null : random.Next(50, 101) / 100m));
            RecordRandomly(random, TimeSpan.FromMinutes(40), time => house.RecordPluggedIn(vehicle.IsPluggedInPath, time, random.Next(2) == 0));
            RecordRandomly(random, TimeSpan.FromMinutes(40), time => house.RecordPluggedIn(vehicle.IsChargingPath, time, random.Next(3) == 0));
        }

        foreach (var charger in SourcesWithVehicles.Chargers)
        {
            RecordRandomly(random, TimeSpan.FromMinutes(30), time =>
                house.Record(charger.PhasesPath!, time, random.Next(4) switch { 0 => null, 1 => 3m, _ => 1m }));
        }
    }

    // Sometimes nothing, and sometimes a wrong level.
    private static void RecordLevels(Random random, RecordedHouse house, string path, DateTimeOffset? changedFrom)
    {
        var other = new Random(1);
        RecordRandomly(random, TimeSpan.FromMinutes(25), time =>
        {
            var level = random.Next(10) switch { 0 => (decimal?)null, 1 => 1.5m, _ => random.Next(0, 70) / 100m };
            (time, level) = time >= changedFrom ? (time.AddMinutes(other.Next(0, 20)), other.Next(0, 70) / 100m) : (time, level);
            house.Record(path, time, level);
        });
    }

    /// <summary>Records what an energy manager did, which does not fit what the chargers really did. Often values are not known for a while.</summary>
    public static void RecordControl(Random random, RecordedHouse house)
    {
        FlexibleLoadMode[] modes = [FlexibleLoadMode.Optimize, FlexibleLoadMode.Optimize, FlexibleLoadMode.Off, FlexibleLoadMode.Normal, FlexibleLoadMode.Fast];
        var (reasons, states) = (Enum.GetValues<LoadReasonKind>(), Enum.GetValues<LoadControlState>());
        foreach (var path in new[] { "/IsControlling", "/Other/IsControlling", "/Third/IsControlling" })
        {
            RecordRandomly(random, TimeSpan.FromHours(3), time => house.RecordPluggedIn(path, time, PickOrNull(random, true, true, false)));
        }

        foreach (var other in SourcesWithControl.OtherManagers)
        {
            RecordRandomly(random, TimeSpan.FromMinutes(20), time => house.Record(other.RequestedPowerPath!, time, PickOrNull(random, 0m, 4140m, 11040m)));
            RecordRandomly(random, TimeSpan.FromMinutes(20), time => house.RecordName(other.ReasonPath ?? "/Unused", time, PickOrNull(random, reasons)));
            RecordRandomly(random, TimeSpan.FromMinutes(20), time => house.RecordName(other.StatePath ?? "/Unused", time, PickOrNull(random, states)));
        }

        foreach (var control in SourcesWithControl.Chargers.Select(charger => charger.Control!))
        {
            RecordRandomly(random, TimeSpan.FromHours(4), time => house.RecordName(control.ModePath!, time, PickOrNull(random, modes)));
            RecordRandomly(random, TimeSpan.FromMinutes(20), time => house.Record(control.RequestedPowerPath!, time, PickOrNull(random, 0m, 1380m, 4140m, 6900m, 11040m)));
            RecordRandomly(random, TimeSpan.FromMinutes(20), time => house.RecordName(control.ReasonPath!, time, PickOrNull(random, reasons)));
            RecordRandomly(random, TimeSpan.FromMinutes(20), time => house.RecordName(control.StatePath!, time, PickOrNull(random, states)));
        }
    }

    private static T? PickOrNull<T>(Random random, params T[] values)
        where T : struct =>
        random.Next(6) == 0 ? null : values[random.Next(values.Length)];

    private static RecordedVehicle CreateVehicle(string loadId, string name) =>
        new(loadId, name, $"/{name}/BatteryLevel", $"/{name}/ChargeLimit", $"/{name}/IsPluggedIn", $"/{name}/IsCharging");

    private static void RecordPlugChange(Random random, RecordedHouse house, string path, DateTimeOffset time)
    {
        house.RecordPluggedIn(path, time, random.Next(5) switch { 0 => null, 1 or 2 => false, _ => true });
        if (random.Next(3) == 0)
        {
            house.RecordPluggedIn(path, time.AddSeconds(random.Next(1, 300)), random.Next(2) == 0);
        }

        if (random.Next(4) == 0)
        {
            house.RecordPluggedIn(path, time.AddSeconds(random.Next(1, 30)), null);
        }
    }

    private static void RecordPowerChanges(Random random, RecordedHouse house, string path, DateTimeOffset time)
    {
        house.Record(path, time, random.Next(6) switch { 0 => null, 1 or 2 => 0m, _ => random.Next(1_000, 11_000) });
        for (var change = random.Next(6) == 0 ? random.Next(60) : 0; change > 0; change--)
        {
            time = time.AddSeconds(random.Next(20, 90));
            house.Record(path, time, random.Next(1_000, 11_000));
        }
    }

    private static void RecordRandomly(Random random, TimeSpan averageInterval, Action<DateTimeOffset> record)
    {
        for (var time = Start.AddMinutes(-30); time < At(StepCount + 60); time += averageInterval * 2 * random.NextDouble())
        {
            record(time);
        }
    }

    private static DateTimeOffset At(int step) => Start + step * RecordedHouse.Step;
}
