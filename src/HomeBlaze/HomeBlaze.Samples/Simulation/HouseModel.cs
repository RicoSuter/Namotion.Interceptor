using System.Collections.Immutable;
using HomeBlaze.Energy.Simulation.House;
using HomeBlaze.Samples.Charging;
using HomeBlaze.Services;

namespace HomeBlaze.Samples.Simulation;

/// <summary>
/// Calculates how a house with PV, battery and cars lives. The same options and the same start give the same days.
/// </summary>
/// <param name="options">The properties of the house.</param>
/// <param name="timeZone">The time zone of the house.</param>
internal sealed class HouseModel(HouseOptions options, TimeZoneInfo timeZone)
{
    private const decimal InitialBatteryLevel = 0.5m;
    private const decimal CloudShare = 0.2m;

    /// <summary>The properties of the house.</summary>
    public HouseOptions Options { get; } = options;

    /// <summary>
    /// Starts the house. It has already lived for a day, so that battery and cars are as on any other day.
    /// </summary>
    public HouseState Start(DateTimeOffset time)
    {
        var start = new HouseState(
            time.AddDays(-1), new VirtualHouse(Options.Battery, InitialBatteryLevel), ImmutableDictionary<string, ChargerState>.Empty);
        return Advance(start, time, isCloudy: false);
    }

    /// <summary>
    /// Lets the house live until a time, in steps of at most a minute. Chargers that the state does not know are added, also when no time passes.
    /// </summary>
    /// <param name="state">The state of the house.</param>
    /// <param name="until">The time.</param>
    /// <param name="isCloudy">Whether a cloud covers the sun in addition to the weather.</param>
    public HouseState Advance(HouseState state, DateTimeOffset until, bool isCloudy)
    {
        state = WithChargers(state);
        while (state.Time < until)
        {
            var end = GetNextMinute(state.Time);
            state = Step(state, end < until ? end : until, isCloudy);
        }

        return state;
    }

    /// <summary>
    /// Gets the powers from the time of the state on, which must know all chargers.
    /// </summary>
    /// <inheritdoc cref="Advance" path="/param"/>
    public HouseFlows GetFlows(HouseState state, bool isCloudy) =>
        Calculate(state, GetNextMinute(state.Time) - state.Time, isCloudy, out _, out _);

    private HouseState Step(HouseState state, DateTimeOffset end, bool isCloudy)
    {
        var duration = end - state.Time;
        var flows = Calculate(state, duration, isCloudy, out var house, out var cars);

        var localTime = GetScheduleTime(state.Time);
        var localEnd = GetScheduleTime(end);
        var chargers = ImmutableDictionary.CreateBuilder<string, ChargerState>();
        foreach (var charger in Options.Chargers)
        {
            var next = state.Chargers[charger.Name];
            next = next with
            {
                Car = cars[charger.Name],
                ChargedEnergy = next.ChargedEnergy + next.Car.RemainingEnergy - cars[charger.Name].RemainingEnergy
            };

            // Only an arrival or a departure changes something, so that a car that was unplugged by hand stays so until then. One that was plugged in
            // by hand takes the place of the arriving one.
            var (wasHome, isHome) = (charger.Schedule.IsHome(localTime), charger.Schedule.IsHome(localEnd));
            if (isHome && !wasHome && !next.IsPluggedIn)
            {
                next = next.PlugIn(end, charger.DailyEnergy, charger.MaximumPower);
            }
            else if (wasHome && !isHome)
            {
                next = next.Unplug();
            }

            chargers.Add(charger.Name, charger.ReportsBetween(localTime, localEnd) ? next.Report(charger, end) : next);
        }

        return new HouseState(end, house, chargers.ToImmutable())
        {
            ImportedEnergy = state.ImportedEnergy + GetEnergy(Math.Max(0m, flows.GridPower), duration),
            ExportedEnergy = state.ExportedEnergy + GetEnergy(Math.Max(0m, -flows.GridPower), duration),
            ProducedEnergy = state.ProducedEnergy + GetEnergy(flows.PvPower, duration),
            HouseholdEnergy = state.HouseholdEnergy + GetEnergy(flows.HouseholdPower, duration)
        };
    }

    private HouseFlows Calculate(
        HouseState state, TimeSpan duration, bool isCloudy, out VirtualHouse house, out Dictionary<string, VehicleModel> cars)
    {
        var chargingPowers = ImmutableDictionary.CreateBuilder<string, decimal>();
        cars = [];
        foreach (var (charger, current) in GetCurrents(state))
        {
            cars[charger.Name] = state.Chargers[charger.Name].Car.Step(charger.GetPower(current), duration, out var chargingPower);
            chargingPowers[charger.Name] = decimal.Round(chargingPower);
        }

        var localTime = GetLocalTime(state.Time);
        var pvPower = decimal.Round(Options.PeakPower * (decimal)Options.Weather.GetSunlight(localTime) * (isCloudy ? CloudShare : 1m));
        var householdPower = Options.Household.GetPower(localTime);
        var consumption = householdPower + chargingPowers.Values.Sum();
        house = state.House.Step(pvPower, consumption, duration, out var step);

        // Towards zero, so that the battery never charges from the grid.
        var batteryPower = decimal.Truncate(step.BatteryPower);
        return new HouseFlows(pvPower, householdPower, batteryPower, consumption - pvPower - batteryPower, chargingPowers.ToImmutable());
    }

    private IEnumerable<(ChargerOptions Charger, decimal Current)> GetCurrents(HouseState state)
    {
        var charging = Options.Chargers
            .Where(charger => state.Chargers[charger.Name].WantsToCharge)
            .OrderBy(charger => state.Chargers[charger.Name].PluggedInAt)
            .ToArray();
        var currents = SharedCable.GetCurrents(
            Options.SharedCableCurrent,
            [.. charging.Select(charger => Math.Min(state.Chargers[charger.Name].MaximumCurrent, charger.InstallationCurrent))]);
        return charging.Zip(currents)
            .Concat(Options.Chargers.Except(charging).Select(charger => (charger, 0m)));
    }

    // The car of a charger that was just configured has just arrived when it is at home.
    private HouseState WithChargers(HouseState state)
    {
        foreach (var charger in Options.Chargers)
        {
            if (!state.Chargers.ContainsKey(charger.Name))
            {
                var added = new ChargerState(charger.InstallationCurrent);
                if (charger.Schedule.IsHome(GetScheduleTime(state.Time)))
                {
                    added = added.PlugIn(state.Time, charger.DailyEnergy, charger.MaximumPower);
                }

                state = state with { Chargers = state.Chargers.Add(charger.Name, added.Report(charger, state.Time)) };
            }
        }

        return state;
    }

    private DateTime GetLocalTime(DateTimeOffset time) => TimeZoneInfo.ConvertTime(time, timeZone).DateTime;

    // Passes every time of a day once, also when the clocks go back. Otherwise a car would come and go twice.
    private DateTime GetScheduleTime(DateTimeOffset time) => GetLocalTime(time).Date + LocalClock.GetTimeOfDay(time, timeZone);

    private static DateTimeOffset GetNextMinute(DateTimeOffset time) => time.AddTicks(TimeSpan.TicksPerMinute - time.Ticks % TimeSpan.TicksPerMinute);

    private static decimal GetEnergy(decimal power, TimeSpan duration) => power * duration.Ticks / TimeSpan.TicksPerHour;
}
