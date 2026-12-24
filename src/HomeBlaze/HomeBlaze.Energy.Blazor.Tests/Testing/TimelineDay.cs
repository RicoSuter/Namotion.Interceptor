using System.Collections.Immutable;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Results.Profiles;
using HomeBlaze.Energy.Results.RealManager;
using HomeBlaze.Energy.Simulation.House;

namespace HomeBlaze.Energy.Blazor.Tests.Testing;

/// <summary>Results with the given periods and sessions on the day before <see cref="TestResults.Now"/>, with times in hours of this day.</summary>
internal static class TimelineDay
{
    public static readonly DateOnly Date = DateOnly.FromDateTime(TestResults.Now.UtcDateTime).AddDays(-1);

    public static DateTimeOffset At(double hour) => new DateTimeOffset(Date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).AddSeconds(Math.Round(hour * 3600));

    /// <summary>A car that charges. All of its energy comes from the sun unless another source is given.</summary>
    public static LoadPeriod Charging(
        double from, double to, decimal minimum, decimal? maximum = null, LoadReasonKind? reason = null, EnergySplit? energy = null)
    {
        var average = (minimum + (maximum ?? minimum)) / 2m;
        var split = energy ?? new EnergySplit(average * (decimal)(to - from), 0m, 0m);
        return new LoadPeriod(At(from), At(to), reason, minimum, maximum ?? minimum, split, split.FromPv * 0.0001m, split.FromGrid * 0.0003m);
    }

    /// <summary>A car that is plugged in and does not charge.</summary>
    public static LoadPeriod Idle(double from, double to, LoadReasonKind? reason = null) =>
        new(At(from), At(to), reason, 0m, 0m, new EnergySplit(), 0m, 0m);

    /// <param name="pluggedIn">When the car was plugged in.</param>
    /// <param name="unplugged">When it left, or null while it is still plugged in.</param>
    /// <param name="real">When it really charged first and last, without an end while it still charges, or null when it did not.</param>
    /// <param name="managed">The same with the manager.</param>
    /// <param name="missingEnergy">The energy in Wh that it lacks with the manager.</param>
    /// <param name="loadId">The charger.</param>
    public static SessionResult Session(
        double pluggedIn, double? unplugged, (double From, double? To)? real, (double From, double? To)? managed, decimal missingEnergy = 0m, string loadId = "Left")
    {
        return new SessionResult(
            loadId, At(pluggedIn), AtOrNull(unplugged), 1m, CreateCharging(real, 0m), CreateCharging(real, 0m), CreateCharging(managed, missingEnergy));

        static SessionCharging CreateCharging((double From, double? To)? charging, decimal missingEnergy) => new(
            AtOrNull(charging?.From),
            AtOrNull(charging?.To),
            new EnergySplit(charging is null ? 0m : 10_000m, 0m, 0m),
            new EnergyCost(charging is null ? 0m : 1m, 0m, 0m),
            missingEnergy);

        static DateTimeOffset? AtOrNull(double? hour) => hour is { } value ? At(value) : null;
    }

    /// <summary>Creates the results of the load "Left".</summary>
    /// <param name="real">What the only car really did.</param>
    /// <param name="managed">What it did with the manager.</param>
    /// <param name="sessions">The sessions.</param>
    /// <param name="to">The end of the simulated time, or null for <see cref="TestResults.Now"/>.</param>
    public static SimulationComparison Create(LoadPeriod[] real, LoadPeriod[] managed, SessionResult[] sessions, double? to = null) =>
        CreateForLoads(new() { ["Left"] = real }, new() { ["Left"] = managed }, sessions, to);

    /// <summary>Creates the results of the load "Left" with an energy manager that really controlled it.</summary>
    /// <param name="active">When it controlled the car.</param>
    /// <param name="real">What the only car really did.</param>
    /// <param name="withoutManager">What it did in the simulation without the manager.</param>
    /// <param name="managed">What it did in the one with the manager.</param>
    /// <param name="sessions">The sessions.</param>
    public static SimulationComparison CreateControlled(
        (double From, double To)[] active, LoadPeriod[] real, LoadPeriod[] withoutManager, LoadPeriod[] managed, SessionResult[] sessions)
    {
        var results = Create(real, managed, sessions);
        var others = Create(withoutManager, managed, sessions);
        return results with
        {
            ActivePeriods = [.. active.Select(period => new ActivePeriod(At(period.From), At(period.To)))],
            DayProfiles = [.. results.DayProfiles.Zip(others.DayProfiles).Select(days => days.First with { WithoutManager = days.Second.Real })]
        };
    }

    /// <summary>Creates the results of several loads.</summary>
    public static SimulationComparison CreateForLoads(
        Dictionary<string, LoadPeriod[]> real, Dictionary<string, LoadPeriod[]> managed, SessionResult[] sessions, double? to = null)
    {
        var end = to is { } hour ? At(hour) : TestResults.Now;
        var days = Enumerable.Range(-1, 3)
            .Where(day => At(24 * day) < end)
            .Select(day => CreateProfile(day, end, real, managed));
        return TestResults.Create(to: end) with { Sessions = [.. sessions], DayProfiles = [.. days] };
    }

    private static DayProfile CreateProfile(int day, DateTimeOffset end, Dictionary<string, LoadPeriod[]> real, Dictionary<string, LoadPeriod[]> managed)
    {
        var (from, to) = (At(24 * day), At(24 * (day + 1)));
        var intervals = (int)(((end < to ? end : to) - from) / DayProfile.Interval);
        var profile = TestResults.Profile(Date.AddDays(day), intervals) with { PvPower = [.. Enumerable.Repeat(1000f, intervals)] };
        return profile with
        {
            Real = profile.Real with { Loads = CreateLoads(real) },
            WithoutManager = profile.WithoutManager with { Loads = CreateLoads(real) },
            WithManager = profile.WithManager with { Loads = CreateLoads(managed) }
        };

        ImmutableArray<LoadProfile> CreateLoads(Dictionary<string, LoadPeriod[]> loads) => [.. loads.Select(load => new LoadProfile(
            load.Key, [.. Enumerable.Repeat(0f, intervals)], [.. load.Value.Where(period => period.From >= from && period.From < to)]))];
    }
}
