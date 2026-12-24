using System.Collections.Immutable;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Results.Profiles;
using HomeBlaze.Energy.Simulation.House;

namespace HomeBlaze.Energy.Blazor.Tests.Testing;

/// <summary>Results of a simulation that ends at <see cref="Now"/>, as the energy manager publishes them.</summary>
internal static class TestResults
{
    public static readonly DateTimeOffset Now = new(2026, 5, 20, 14, 0, 0, TimeSpan.Zero);

    /// <summary>14 summer days that cost 50 without and 37 with the manager, whose battery ends 4 kWh lower, at 0.25 per kWh.</summary>
    public static SimulationComparison Create(
        decimal costWithout = 50m,
        decimal costWith = 37m,
        decimal batteryChangeWith = -4000m,
        decimal missingEnergyWith = 0m,
        int days = 14,
        DateTimeOffset? to = null,
        decimal coveredShare = 1m)
    {
        var end = to ?? Now;
        var from = end.AddDays(-days);
        return new SimulationComparison(
            from,
            end,
            coveredShare,
            from,
            0.25m,
            Totals(48m, 200_000m, 100_000m),
            Totals(costWithout, 204_000m, 99_000m),
            Totals(costWith, 150_000m, 60_000m, batteryChangeWith, missingEnergyWith),
            0m,
            0m,
            [.. Enumerable.Range(0, days + 1).Select(day => Day(DateOnly.FromDateTime(from.UtcDateTime).AddDays(day)))],
            [],
            []);
    }

    public static EnergyTotals Totals(
        decimal cost, decimal imported = 0m, decimal exported = 0m, decimal batteryChange = 0m, decimal missingEnergy = 0m) =>
        new(imported, exported, cost, 400_000m, batteryChange, [new LoadTotals("Left", new EnergySplit(), missingEnergy)]);

    /// <summary>A session from 08:15 to 17:30 of the day before <see cref="Now"/> that charged 10 kWh at once, or slowly from the sun.</summary>
    public static SessionResult Session(
        bool isOpen = false, decimal coveredShare = 1m, decimal missingEnergy = 0m, string loadId = "Left", int daysAgo = 1)
    {
        var day = new DateTimeOffset(Now.Date.AddDays(-daysAgo), TimeSpan.Zero);
        var plugIn = day.AddHours(8.25);
        return new SessionResult(
            loadId,
            plugIn,
            isOpen ? null : day.AddHours(17.5),
            coveredShare,
            Charging(plugIn, TimeSpan.FromHours(1), new EnergySplit(2000m, 1000m, 7000m), 2.4m),
            Charging(plugIn, TimeSpan.FromHours(1), new EnergySplit(2000m, 1000m, 7000m), 2.4m),
            Charging(plugIn.AddHours(2), TimeSpan.FromHours(3), new EnergySplit(10_000m - missingEnergy, 0m, 0m), 0.8m, missingEnergy));
    }

    /// <summary>A session from 08:15 to 17:30 of a car that was only plugged in.</summary>
    public static SessionResult IdleSession(int daysAgo = 1)
    {
        var session = Session(daysAgo: daysAgo);
        var charging = new SessionCharging(null, null, new EnergySplit(), new EnergyCost(), 0m);
        return session with { Real = charging, WithoutManager = charging, WithManager = charging };
    }

    /// <summary>A day with 4 kW of sun from 10:00 to 16:00 and a car that charges from 08:00, or with the manager from 11:00. Nothing was recorded from 20:00.</summary>
    public static DayProfile Profile(DateOnly date, int intervals = 288)
    {
        var start = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        return new DayProfile(
            date,
            start,
            Values(hour => hour is >= 10 and < 16 ? 4000f : 0f),
            Values(_ => 500f),
            Variant(8),
            Variant(9),
            Variant(11));

        VariantProfile Variant(int chargingHour) => new(
            Values(hour => hour / 24f),
            [new LoadProfile("Left", Values(hour => hour == chargingHour ? 4140f : 0f), [])]);

        ImmutableArray<float> Values(Func<int, float> getValue) =>
            [.. Enumerable.Range(0, intervals).Select(index => index / 12 >= 20 ? float.NaN : getValue(index / 12))];
    }

    private static SessionCharging Charging(
        DateTimeOffset start, TimeSpan duration, EnergySplit energy, decimal cost, decimal missingEnergy = 0m) =>
        new(start, start + duration, energy, new EnergyCost(0m, 0m, cost), missingEnergy);

    private static DayResult Day(DateOnly date) =>
        new(date, 1m, false, Totals(3m, 10_000m, 10_000m), Totals(3.1m, 10_400m, 9_900m), Totals(2m, 8_000m, 6_000m));
}
