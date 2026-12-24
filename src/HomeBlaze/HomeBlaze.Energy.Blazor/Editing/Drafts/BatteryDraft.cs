using HomeBlaze.Energy.Site;

namespace HomeBlaze.Energy.Blazor.Editing.Drafts;

/// <summary>A house battery while it is edited.</summary>
public sealed class BatteryDraft : DraftItem
{
    internal BatteryDraft()
        : this(new BatteryReference())
    {
    }

    private BatteryDraft(BatteryReference battery)
    {
        LevelPath = battery.LevelPath;
        PowerPath = battery.PowerPath;
        IsInverted = battery.IsInverted;
        Capacity = battery.Capacity;
        ReserveLevel = battery.ReserveLevel;
        MaximumChargePower = battery.MaximumChargePower;
        MaximumDischargePower = battery.MaximumDischargePower;
        RoundTripEfficiency = battery.RoundTripEfficiency;
    }

    internal string? LevelPath { get; set; }

    internal string? PowerPath { get; set; }

    internal bool IsInverted { get; set; }

    /// <summary>In kWh.</summary>
    internal decimal? Capacity { get; set; }

    /// <summary>From 0 to 1.</summary>
    internal decimal ReserveLevel { get; set; }

    /// <summary>In W.</summary>
    internal decimal? MaximumChargePower { get; set; }

    /// <summary>In W.</summary>
    internal decimal? MaximumDischargePower { get; set; }

    /// <summary>From 0 to 1.</summary>
    internal decimal RoundTripEfficiency { get; set; }

    /// <summary>Whether the dialog has chosen the paths and the owner has not changed them since.</summary>
    internal bool IsSuggested { get; set; }

    internal static BatteryDraft From(BatteryReference battery) => new(battery);

    internal BatteryReference ToReference() => new()
    {
        LevelPath = LevelPath,
        PowerPath = PowerPath,
        IsInverted = IsInverted,
        Capacity = Capacity,
        ReserveLevel = ReserveLevel,
        MaximumChargePower = MaximumChargePower,
        MaximumDischargePower = MaximumDischargePower,
        RoundTripEfficiency = RoundTripEfficiency
    };
}
