using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Site.Reading;

namespace HomeBlaze.Energy.Control;

/// <summary>
/// Creates the input of the allocation for a load that is controlled.
/// </summary>
internal static class LoadInputFactory
{
    /// <summary>
    /// Creates the input.
    /// </summary>
    /// <param name="load">The load, which has a configuration and a reading.</param>
    /// <param name="now">The current time.</param>
    /// <param name="isSurplusMissing">Whether the surplus has not been known for some minutes.</param>
    /// <param name="isSurplusUncertain">Whether the surplus is not known now, so that everything stays as it is.</param>
    /// <returns>The input, and whether the load does what its setting for missing data says.</returns>
    public static (LoadInput Input, bool IsDataMissing) Create(ManagedLoad load, DateTimeOffset now, bool isSurplusMissing, bool isSurplusUncertain)
    {
        var (setup, reading, status) = (load.Setup!, load.Reading!, load.Status);
        var requestsFastPower = load.Session.RequestsFastPower;
        var (mode, model, isDataMissing) = requestsFastPower
            ? (setup.Settings.Mode, status.PowerModel, false)
            : GetMode(load, setup.Settings, isSurplusMissing || reading.Missing is not null, isSurplusUncertain);

        var options = setup.CreateOptions(model);
        if (load.Condition.DidNotStart)
        {
            options = options with { WhenNoSurplus = WhenNoSurplus.Minimum };
        }

        var input = new LoadInput(
            setup.Name,
            mode,
            setup.Settings.Priority,
            model,
            load.Condition.IsSteerable,
            load.Session.Level ?? setup.Load.FillLevel,
            GetPower(load, reading, status),
            requestsFastPower,
            options,
            setup.Settings.Allowance,
            load.Circuit,
            load.Allocation)
        {
            SettlingUntil = GetSettlingEnd(load, now, isSurplusUncertain)
        };
        return (input, isDataMissing);
    }

    // Only a power that belongs to the last decision. That a device that is still held off draws nothing does not mean that it is full.
    private static decimal? GetPower(ManagedLoad load, LoadPowerReading reading, LoadControlStatus status)
    {
        var setpoint = load.Allocation.Setpoint;
        var isApplied = setpoint.Kind != LoadSetpointKind.Power || setpoint == load.Controller.AppliedSetpoint;
        return isApplied && !status.IsSwitchedOff ? reading.Power : null;
    }

    // A device that fails again and again must not hold the others each time. Most likely it draws what it drew before, and it counts with the least it can.
    private static DateTimeOffset? GetSettlingEnd(ManagedLoad load, DateTimeOffset now, bool isSurplusUncertain)
    {
        if (isSurplusUncertain)
        {
            return now + TimeSpan.FromMinutes(1);
        }

        return load.Controller.Failures > 0 ? null : load.Reading!.SettlingUntil;
    }

    // Only in mode Optimize without a request for fast power does it matter what the surplus is.
    private static (FlexibleLoadMode Mode, LoadPowerModel? Model, bool IsDataMissing) GetMode(
        ManagedLoad load, FlexibleLoadAdapter settings, bool isMissing, bool isUncertain)
    {
        var model = load.Status.PowerModel;
        if (settings.Mode == FlexibleLoadMode.Optimize && isMissing)
        {
            return settings.WhenDataMissing switch
            {
                WhenDataMissing.Minimum => (FlexibleLoadMode.Fast, GetMinimumModel(model), true),
                WhenDataMissing.Off => (FlexibleLoadMode.Off, model, true),
                _ => (FlexibleLoadMode.Normal, model, true)
            };
        }

        // The allocation would reduce a load that runs by itself to its minimum, because it does not know what it draws.
        return settings.Mode == FlexibleLoadMode.Optimize && isUncertain && load.Allocation.Setpoint.Kind == LoadSetpointKind.Normal
            ? (FlexibleLoadMode.Normal, model, false)
            : (settings.Mode, model, false);
    }

    private static LoadPowerModel? GetMinimumModel(LoadPowerModel? model) => model switch
    {
        ContinuousPowerModel { MinimumPower: var minimum } continuous => new ContinuousPowerModel(minimum, minimum, continuous.Resolution, continuous.Phases),
        _ => model
    };
}
