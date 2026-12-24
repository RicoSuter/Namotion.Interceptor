using System.Globalization;
using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Energy.Simulation.House;
using HomeBlaze.Samples.Charging;

namespace HomeBlaze.Samples.Simulation;

/// <summary>
/// Reads the options of a simulated house from its configuration.
/// </summary>
/// <remarks>Keeps the calculated days, which are the same until their settings change. Not thread-safe.</remarks>
/// <param name="house">The house with the configuration.</param>
internal sealed class HouseConfiguration(SimulatedHouse house)
{
    private const decimal WattHoursPerKilowattHour = 1000m;
    private const decimal MaximumSpeedFactor = 3600m;
    private const int MaximumPersons = 20;
    private const int MaximumInstallationCurrent = 32;

    // The share of the battery that stays for a power cut, and what the battery loses, as usual for a house battery.
    private const decimal ReserveLevel = 0.1m;
    private const decimal RoundTripEfficiency = 0.9m;

    private WeatherPlan? _weather;
    private HouseholdPlan? _household;

    /// <summary>
    /// Reads the options.
    /// </summary>
    /// <param name="chargers">The chargers of the house.</param>
    /// <exception cref="ArgumentException">A setting is invalid. The message names it.</exception>
    public HouseOptions Read(IReadOnlyDictionary<string, SimulatedCharger> chargers)
    {
        var (seed, cloudiness, persons) = (house.Seed, house.Cloudiness, house.Persons);
        ThrowIfNot(house.SpeedFactor is > 0m and <= MaximumSpeedFactor, nameof(house.SpeedFactor), house.SpeedFactor, $"above 0 and at most {MaximumSpeedFactor}");
        ThrowIfNot(house.PeakPower >= 0m, nameof(house.PeakPower), house.PeakPower, "at least 0");
        ThrowIfNot(house.BatteryCapacity >= 0m, nameof(house.BatteryCapacity), house.BatteryCapacity, "at least 0");
        ThrowIfNot(house.MaximumBatteryPower >= 0m, nameof(house.MaximumBatteryPower), house.MaximumBatteryPower, "at least 0");
        ThrowIfNot(cloudiness is >= 0m and <= 1m, nameof(house.Cloudiness), cloudiness, "from 0 to 1");
        ThrowIfNot(persons is >= 0 and <= MaximumPersons, nameof(house.Persons), persons, $"from 0 to {MaximumPersons}");
        if (house.SharedCableCurrent is { } current)
        {
            ThrowIfNot(
                current >= SimulatedCharger.MinimumCurrent,
                nameof(house.SharedCableCurrent), current, $"at least {SimulatedCharger.MinimumCurrent}");
        }

        if (_weather is null || _weather.Seed != seed || _weather.Cloudiness != cloudiness)
        {
            _weather = new WeatherPlan(seed, cloudiness);
        }

        if (_household is null || _household.Seed != seed || _household.Persons != persons)
        {
            _household = new HouseholdPlan(seed, persons);
        }

        var battery = house.BatteryCapacity > 0m
            ? new BatteryOptions(
                house.BatteryCapacity * WattHoursPerKilowattHour, ReserveLevel, house.MaximumBatteryPower, house.MaximumBatteryPower, RoundTripEfficiency)
            : null;
        return new HouseOptions(
            house.PeakPower, battery, _weather, _household, house.SharedCableCurrent,
            [.. chargers.Select(charger => CreateCharger(charger.Key, charger.Value))]);
    }

    private static ChargerOptions CreateCharger(string name, SimulatedCharger charger)
    {
        var prefix = $"Charger '{name}': ";
        if (charger is null)
        {
            throw new ArgumentException($"{prefix}it is empty.");
        }

        ThrowIfNot(charger.Phases is 1 or 3, prefix + nameof(charger.Phases), charger.Phases, "1 or 3");
        ThrowIfNot(
            charger.InstallationCurrent is >= SimulatedCharger.MinimumCurrent and <= MaximumInstallationCurrent,
            prefix + nameof(charger.InstallationCurrent), charger.InstallationCurrent,
            $"from {SimulatedCharger.MinimumCurrent} to {MaximumInstallationCurrent}");
        ThrowIfNot(charger.CarCapacity > 0m, prefix + nameof(charger.CarCapacity), charger.CarCapacity, "above 0");
        ThrowIfNot(
            charger.DailyEnergy >= 0m && charger.DailyEnergy <= charger.CarCapacity,
            prefix + nameof(charger.DailyEnergy), charger.DailyEnergy, "from 0 to the capacity of the car");
        ThrowIfNot(
            charger.ArrivalTime != charger.DepartureTime, prefix + nameof(charger.DepartureTime), charger.DepartureTime, "another time than the arrival");
        ThrowIfNot(
            charger.DaysBetweenEarlyDepartures >= 0, prefix + nameof(charger.DaysBetweenEarlyDepartures), charger.DaysBetweenEarlyDepartures, "at least 0");
        ThrowIfNot(
            charger.CarReportInterval >= TimeSpan.FromMinutes(1) && charger.CarReportInterval <= TimeSpan.FromDays(1),
            prefix + nameof(charger.CarReportInterval), charger.CarReportInterval, "from 1 minute to 1 day");

        return new ChargerOptions(
            name, charger.Phases, charger.InstallationCurrent, charger.CarCapacity * WattHoursPerKilowattHour, charger.DailyEnergy * WattHoursPerKilowattHour,
            new CarSchedule(charger.ArrivalTime, charger.DepartureTime, charger.DaysBetweenEarlyDepartures), charger.CarReportInterval);
    }

    private static void ThrowIfNot(bool isValid, string setting, object value, string expected)
    {
        if (!isValid)
        {
            throw new ArgumentException(string.Create(CultureInfo.InvariantCulture, $"{setting} is {value}. It must be {expected}."));
        }
    }
}
