using System.Collections.Immutable;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Simulation.House;
using HomeBlaze.Energy.Simulation.Recording.Sources;
using HomeBlaze.Energy.Site;

namespace HomeBlaze.Energy.Simulation.Setup;

/// <summary>
/// Creates the batteries of a simulation from their configuration.
/// </summary>
internal static class BatteryFactory
{
    /// <summary>
    /// Creates the recorded batteries, and one simulated battery that stands for all of them, null without any.
    /// </summary>
    /// <exception cref="EnergyConfigurationException">A battery is invalid.</exception>
    public static (ImmutableArray<RecordedBattery> Recorded, BatteryOptions? Simulated) Create(BatteryReference[] batteries, RecordedPaths paths)
    {
        var recorded = new List<RecordedBattery>(batteries.Length);
        var options = new List<BatteryOptions>(batteries.Length);
        for (var index = 0; index < batteries.Length; index++)
        {
            var entry = $"Battery {index + 1}";
            var battery = batteries[index];
            ConfigurationCheck.ThrowIfNull(entry, battery);
            ConfigurationCheck.ThrowIfUnknown(entry, battery.UnknownSettings);
            var batteryOptions = CreateOptions(entry, battery);
            options.Add(batteryOptions);
            recorded.Add(new RecordedBattery(
                entry,
                paths.GetPower(entry, nameof(battery.PowerPath), battery.PowerPath),
                battery.IsInverted,
                paths.GetLevel(entry, nameof(battery.LevelPath), battery.LevelPath),
                batteryOptions.Capacity));
        }

        return ([.. recorded], Combine(options));
    }

    private static BatteryOptions CreateOptions(string entry, BatteryReference battery)
    {
        var capacity = ConfigurationCheck.GetRequired(entry, nameof(battery.Capacity), battery.Capacity);
        var maximumChargePower = ConfigurationCheck.GetRequired(entry, nameof(battery.MaximumChargePower), battery.MaximumChargePower);
        var maximumDischargePower = ConfigurationCheck.GetRequired(entry, nameof(battery.MaximumDischargePower), battery.MaximumDischargePower);
        return ConfigurationCheck.Create(entry, () => new BatteryOptions(
            capacity * EnergyCost.WattHoursPerKilowattHour, battery.ReserveLevel, maximumChargePower, maximumDischargePower, battery.RoundTripEfficiency));
    }

    private static BatteryOptions? Combine(List<BatteryOptions> batteries)
    {
        if (batteries.Count <= 1)
        {
            return batteries.SingleOrDefault();
        }

        var capacity = batteries.Sum(battery => battery.Capacity);
        return new BatteryOptions(
            capacity,
            batteries.Sum(battery => battery.ReserveLevel * battery.Capacity) / capacity,
            batteries.Sum(battery => battery.MaximumChargePower),
            batteries.Sum(battery => battery.MaximumDischargePower),
            batteries.Sum(battery => battery.RoundTripEfficiency * battery.Capacity) / capacity);
    }
}
