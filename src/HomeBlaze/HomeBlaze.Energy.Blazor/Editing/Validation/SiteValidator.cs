using HomeBlaze.Energy.Blazor.Editing.Devices;
using HomeBlaze.Energy.Blazor.Editing.Drafts;
using HomeBlaze.Energy.Blazor.Editing.Fields;
using HomeBlaze.Energy.Blazor.Editing.Fields.Numbers;
using HomeBlaze.Energy.Blazor.Texts;
using HomeBlaze.Energy.Site;

namespace HomeBlaze.Energy.Blazor.Editing.Validation;

/// <summary>Checks the meters and batteries of a draft.</summary>
internal static class SiteValidator
{
    private const string PercentText = "Enter a share from 0 to 100 %.";

    public static IReadOnlyList<DraftProblem> Validate(SiteDraft site, AddressValidator addresses)
    {
        var problems = new ProblemList(EditSection.House);
        foreach (var (index, meter) in site.GridMeters.Index())
        {
            addresses.Check(problems, meter, nameof(meter.Path), GetLabel("Grid meter", index, site.GridMeters.Count), DeviceValueKind.GridPower, meter.Path);
        }

        foreach (var (index, meter) in site.ProductionMeters.Index())
        {
            addresses.Check(problems, meter, nameof(meter.Path), GetLabel("Solar power", index, site.ProductionMeters.Count), DeviceValueKind.SolarPower, meter.Path);
        }

        foreach (var (index, battery) in site.Batteries.Index())
        {
            ValidateBattery(problems, battery, GetLabel("House battery", index, site.Batteries.Count), addresses);
        }

        ValidateLevels(problems, site);
        problems.RequireNumber(site.ResidualPower >= 0m, site.ResidualPower, site, nameof(site.ResidualPower), "Power to leave over", "Enter 0 or more.");
        problems.Require(
            site.Voltage is >= EnergySite.MinimumVoltage and <= EnergySite.MaximumVoltage, site, nameof(site.Voltage), "Voltage",
            $"Enter a voltage from {EnergySite.MinimumVoltage} to {EnergySite.MaximumVoltage} V.");
        return problems.Problems;
    }

    /// <summary>Names an entry of a list, with its number when there are several.</summary>
    public static string GetLabel(string name, int index, int count) => count == 1 ? name : $"{name} {index + 1}";

    private static void ValidateBattery(ProblemList problems, BatteryDraft battery, string label, AddressValidator addresses)
    {
        addresses.Check(problems, battery, nameof(battery.PowerPath), $"{label}: power", DeviceValueKind.BatteryPower, battery.PowerPath);
        addresses.Check(problems, battery, nameof(battery.LevelPath), $"{label}: charge level", DeviceValueKind.BatteryLevel, battery.LevelPath);
        RequireNumber(problems, battery, nameof(battery.Capacity), $"{label}: size", battery.Capacity, allowsZero: false);
        RequireNumber(problems, battery, nameof(battery.MaximumChargePower), $"{label}: charges with", battery.MaximumChargePower, allowsZero: true);
        RequireNumber(problems, battery, nameof(battery.MaximumDischargePower), $"{label}: supplies", battery.MaximumDischargePower, allowsZero: true);
        problems.Require(IsShare(battery.ReserveLevel), battery, nameof(battery.ReserveLevel), $"{label}: stops at", PercentText);
        problems.Require(
            battery.RoundTripEfficiency is > 0m and <= 1m, battery, nameof(battery.RoundTripEfficiency), $"{label}: efficiency",
            "Enter a share above 0 and up to 100 %.");
    }

    private static void RequireNumber(ProblemList problems, BatteryDraft battery, string setting, string label, decimal? value, bool allowsZero)
    {
        if (value is null)
        {
            problems.AddMissing(battery, setting, label, "Still needed.");
        }
        else
        {
            problems.RequireNumber(value > 0m || (allowsZero && value == 0m), value, battery, setting, label, allowsZero ? "Enter 0 or more." : "Enter a number above 0.");
        }
    }

    private static void ValidateLevels(ProblemList problems, SiteDraft site)
    {
        problems.Require(IsShare(site.PriorityLevel), site, nameof(site.PriorityLevel), "Battery comes first", PercentText);
        ValidateBufferLevel(problems, site, nameof(site.BufferLevel), "Battery helps the car", site.BufferLevel);
        ValidateBufferLevel(problems, site, nameof(site.BufferStartLevel), "Battery starts the car", site.BufferStartLevel);
    }

    private static void ValidateBufferLevel(ProblemList problems, SiteDraft site, string setting, string label, decimal level)
    {
        if (!IsShare(level))
        {
            problems.Add(site, setting, label, PercentText);
        }
        else if (level < 1m && GetReserveLevel(site) is { } reserve && level <= reserve)
        {
            problems.Add(
                site, setting, label,
                $"The battery already stops at {EnergyFormat.Percent(reserve)}. Enter a higher share, or 100 % to switch this off.");
        }
    }

    // Several batteries count as one large one. Null without one, or while its numbers are not valid themselves.
    private static decimal? GetReserveLevel(SiteDraft site)
    {
        if (site.Batteries.Count == 0 || !site.Batteries.TrueForAll(battery => battery.Capacity is > 0m and var capacity && NumberText.IsCalculable(capacity) && IsShare(battery.ReserveLevel)))
        {
            return null;
        }

        return site.Batteries is [var single]
            ? single.ReserveLevel
            : site.Batteries.Sum(battery => battery.ReserveLevel * battery.Capacity!.Value) / site.Batteries.Sum(battery => battery.Capacity!.Value);
    }

    private static bool IsShare(decimal value) => value is >= 0m and <= 1m;
}
