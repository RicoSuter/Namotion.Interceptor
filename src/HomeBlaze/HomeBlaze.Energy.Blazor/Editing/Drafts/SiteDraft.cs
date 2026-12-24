using HomeBlaze.Energy.Site;

namespace HomeBlaze.Energy.Blazor.Editing.Drafts;

/// <summary>The meters and batteries of a house while they are edited. There is always a grid meter, without a path until one is chosen.</summary>
public sealed class SiteDraft : DraftItem
{
    internal SiteDraft(EnergySite site)
    {
        // An empty entry of a file holds nothing that could be kept.
        GridMeters.AddRange(site.GridMeters.Where(meter => meter is not null).Select(MeterDraft.From));
        ProductionMeters.AddRange(site.ProductionMeters.Where(meter => meter is not null).Select(MeterDraft.From));
        Batteries.AddRange(site.Batteries.Where(battery => battery is not null).Select(BatteryDraft.From));
        ProductionIncludesBattery = site.ProductionIncludesBattery;
        PriorityLevel = site.PriorityLevel;
        BufferLevel = site.BufferLevel;
        BufferStartLevel = site.BufferStartLevel;
        ResidualPower = site.ResidualPower;
        Voltage = site.Voltage;
        if (GridMeters.Count == 0)
        {
            GridMeters.Add(new MeterDraft());
        }
    }

    internal List<MeterDraft> GridMeters { get; } = [];

    internal List<MeterDraft> ProductionMeters { get; } = [];

    internal bool ProductionIncludesBattery { get; set; }

    /// <summary>Whether the owner has chosen <see cref="ProductionIncludesBattery"/>.</summary>
    internal bool IsBatteryInclusionChosen { get; set; }

    /// <summary>Whether the dialog has chosen <see cref="ProductionIncludesBattery"/> from the present values.</summary>
    internal bool IsBatteryInclusionSuggested { get; set; }

    /// <summary>The meters for which the dialog has last looked at <see cref="ProductionIncludesBattery"/>, see <see cref="DescribeMeters"/>.</summary>
    internal string? MetersOfBatteryInclusion { get; set; }

    internal List<BatteryDraft> Batteries { get; } = [];

    /// <summary>From 0 to 1.</summary>
    internal decimal PriorityLevel { get; set; }

    /// <summary>From 0 to 1.</summary>
    internal decimal BufferLevel { get; set; }

    /// <summary>From 0 to 1.</summary>
    internal decimal BufferStartLevel { get; set; }

    /// <summary>In W.</summary>
    internal decimal ResidualPower { get; set; }

    /// <summary>Of a phase in V.</summary>
    internal decimal Voltage { get; set; }

    /// <summary>Gets a text that changes with every address and direction.</summary>
    internal string DescribeMeters() => string.Join('|', GridMeters.Concat(ProductionMeters).Select(meter => $"{meter.Path} {meter.IsInverted}")
        .Concat(Batteries.Select(battery => $"{battery.PowerPath} {battery.IsInverted}")));

    internal EnergySite ToSite() => new()
    {
        GridMeters = [.. GridMeters.Select(meter => meter.ToReference())],
        ProductionMeters = [.. ProductionMeters.Select(meter => meter.ToReference())],
        ProductionIncludesBattery = ProductionIncludesBattery,
        Batteries = [.. Batteries.Select(battery => battery.ToReference())],
        PriorityLevel = PriorityLevel,
        BufferLevel = BufferLevel,
        BufferStartLevel = BufferStartLevel,
        ResidualPower = ResidualPower,
        Voltage = Voltage
    };
}
