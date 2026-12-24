using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Energy.Blazor.Editing.Devices.Live;
using HomeBlaze.Energy.Blazor.Editing.Drafts;
using HomeBlaze.Energy.Blazor.Texts;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Site;
using Namotion.Interceptor.Registry;

namespace HomeBlaze.Energy.Blazor.Editing.Devices;

/// <summary>Chooses the title of a new energy manager, its currency, and the devices for which there is only one that fits by its type.</summary>
/// <param name="values">The values of the installation.</param>
internal sealed class DeviceSuggestions(DeviceValues values)
{
    /// <summary>Whether nothing has been configured yet.</summary>
    public static bool IsEmpty(EnergyManager manager) =>
        manager.Site is { GridMeters.Length: 0, ProductionMeters.Length: 0, Batteries.Length: 0 }
        && manager.Loads.Count == 0
        && manager.Tariff is { ImportPrice: null, ExportPrice: null };

    /// <summary>Fills in what is clear, and adds an empty solar system, which nearly everybody has who needs an energy manager.</summary>
    public void Apply(EnergyManagerDraft draft)
    {
        // Without one, the menu shows the name of the file.
        draft.Title = string.IsNullOrWhiteSpace(draft.Title) ? EnergyManager.DefaultTitle : draft.Title;
        if (FindSingle(DeviceValueKind.GridPower) is { } gridPath)
        {
            (draft.Site.GridMeters[0].Path, draft.Site.GridMeters[0].IsSuggested) = (gridPath, true);
        }

        if (string.IsNullOrWhiteSpace(draft.Tariff.Currency) && CurrencyText.Detected is { } currency)
        {
            (draft.Tariff.Currency, draft.Tariff.IsCurrencySuggested) = (currency, true);
        }

        draft.Site.ProductionMeters.Add(new MeterDraft());
        if (FindBattery() is { } battery)
        {
            draft.Site.Batteries.Add(battery);
        }

        if (values.Find(DeviceValueKind.Charger) is [var charger])
        {
            draft.Loads.Add(CreateLoad(draft, charger, isSuggested: true));
        }
    }

    /// <summary>
    /// Chooses whether the solar value contains the battery, when the present values show it and the owner has not chosen it. Other meters or directions
    /// need a new choice, so it starts again from the default.
    /// </summary>
    public void UpdateBatteryInclusion(SiteDraft site)
    {
        if (site.IsBatteryInclusionChosen)
        {
            return;
        }

        var meters = site.DescribeMeters();
        if (site.MetersOfBatteryInclusion != meters)
        {
            (site.MetersOfBatteryInclusion, site.IsBatteryInclusionSuggested) = (meters, false);
            site.ProductionIncludesBattery = new EnergySite().ProductionIncludesBattery;
        }

        if (!site.IsBatteryInclusionSuggested && SolarBatteryCheck.Read(site, values) is { } reading)
        {
            (site.ProductionIncludesBattery, site.IsBatteryInclusionSuggested) = (reading.IsBatteryIncluded, true);
        }
    }

    /// <summary>Creates a wallbox with a name of its own that comes first together with the first ones.</summary>
    public static ChargerLoadDraft CreateLoad(EnergyManagerDraft draft, DeviceValue charger, bool isSuggested = false) =>
        new(UniqueNames.Create(EntryName.Create(charger.Name) ?? "Wallbox", draft.LoadNames))
        {
            ChargerPath = charger.Path,
            Priority = draft.Loads.Select(load => load.Priority).DefaultIfEmpty(1).Min(),
            IsSuggested = isSuggested
        };

    // Only those of the best rank fit by their type.
    private string? FindSingle(DeviceValueKind kind) => values.Find(kind).Where(value => value.Rank == 0).ToArray() is [var single] ? single.Path : null;

    private BatteryDraft? FindBattery()
    {
        var powerPath = FindSingle(DeviceValueKind.BatteryPower);
        if (powerPath is null || values.FindProperty(powerPath)?.Subject.TryGetRegisteredProperty(nameof(IBatteryState.BatteryLevel)) is not { } level)
        {
            return null;
        }

        return new BatteryDraft { PowerPath = powerPath, LevelPath = values.GetHistoryPath(level), IsSuggested = true };
    }
}
