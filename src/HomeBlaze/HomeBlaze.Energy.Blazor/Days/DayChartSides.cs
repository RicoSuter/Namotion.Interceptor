using System.Collections.Immutable;
using HomeBlaze.Energy.Blazor.Texts;
using HomeBlaze.Energy.Blazor.Timelines;
using HomeBlaze.Energy.Results.Profiles;

namespace HomeBlaze.Energy.Blazor.Days;

/// <summary>
/// The values of a day without and with the energy manager, of which at every time one is real and the other one simulated.
/// </summary>
internal sealed class DayChartSides
{
    private readonly DayProfile _profile;
    private readonly ActiveTime _activeTime;
    private readonly ImmutableArray<ManagerSwitch> _switches;

    /// <param name="profile">The course of the day.</param>
    /// <param name="activeTime">When the energy manager really controlled the cars.</param>
    public DayChartSides(DayProfile profile, ActiveTime activeTime)
    {
        _profile = profile;
        _activeTime = activeTime;
        _switches = activeTime.GetSwitches(profile.Start, profile.Start + profile.PvPower.Length * DayProfile.Interval);
        IsRealWithoutManager = _switches.IsEmpty && !activeTime.Contains(profile.Start);
        (BatteryWithoutManager, BatteryWithManager) = Create(variant => variant.BatteryLevel);
        Loads = [.. profile.Real.Loads.Select((load, index) =>
        {
            var (withoutManager, withManager) = Create(variant => variant.Loads[index].Power);
            return (load.LoadId, withoutManager, withManager);
        })];
    }

    /// <summary>Whether the energy manager controlled nothing on this day.</summary>
    public bool IsRealWithoutManager { get; }

    /// <summary>What the values without the energy manager are.</summary>
    public string Title => IsRealWithoutManager ? VariantText.Real : VariantText.WithoutManager;

    /// <summary>The level from 0 to 1 of the house battery without the energy manager.</summary>
    public ImmutableArray<float> BatteryWithoutManager { get; }

    /// <summary>The level from 0 to 1 of the house battery with it.</summary>
    public ImmutableArray<float> BatteryWithManager { get; }

    /// <summary>The power in W of each charger.</summary>
    public ImmutableArray<(string LoadId, ImmutableArray<float> WithoutManager, ImmutableArray<float> WithManager)> Loads { get; }

    private (ImmutableArray<float> WithoutManager, ImmutableArray<float> WithManager) Create(Func<VariantProfile, ImmutableArray<float>> getValues)
    {
        var (real, withoutManager, withManager) = (getValues(_profile.Real), getValues(_profile.WithoutManager), getValues(_profile.WithManager));
        return (Choose(real, withoutManager, isWithManager: false), Choose(real, withManager, isWithManager: true));
    }

    // The line has a gap at a switch, because the real and the simulated house are not the same one.
    private ImmutableArray<float> Choose(ImmutableArray<float> real, ImmutableArray<float> simulated, bool isWithManager) => [.. real.Select((value, index) =>
    {
        var start = _profile.Start + index * DayProfile.Interval;
        if (_switches.Any(change => change.Time >= start && change.Time < start + DayProfile.Interval))
        {
            return float.NaN;
        }

        return _activeTime.Contains(start) == isWithManager ? value : simulated[index];
    })];
}
