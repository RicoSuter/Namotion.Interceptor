using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Blazor.Editing.Devices;
using HomeBlaze.Energy.Blazor.Editing.Drafts;
using HomeBlaze.Energy.Blazor.Editing.Fields;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;

namespace HomeBlaze.Energy.Blazor.Editing.Validation;

/// <summary>Checks the wallboxes of a draft.</summary>
internal static class LoadValidator
{
    /// <summary>What is said about a name under which an entry would not be found.</summary>
    public const string NameText = "Use a name without / [ ] and %. They have a meaning in addresses.";

    public static IReadOnlyList<DraftProblem> Validate(EnergyManagerDraft draft, AddressValidator addresses, DeviceValues values)
    {
        var problems = new ProblemList(EditSection.Wallboxes);
        if (draft.Loads.Count == 0)
        {
            problems.AddMissing(draft, nameof(draft.Loads), "Wallbox", "Still needed. Add the one that your car charges at.");
        }

        foreach (var (index, load) in draft.Loads.Index())
        {
            var label = SiteValidator.GetLabel("Wallbox", index, draft.Loads.Count);
            addresses.Check(problems, load, nameof(load.ChargerPath), label, DeviceValueKind.Charger, load.ChargerPath);
            ValidateName(problems, draft, load, label);
            ValidateSettings(problems, load, label, CurrentText.GetMinimum(values, load.ChargerPath));
            VehicleValidator.Validate(problems, load, label, addresses);
            if (load.HasOwnTiming)
            {
                TimingValidator.Validate(problems, load.Timing, $"{label}: ");
            }
        }

        return problems.Problems;
    }

    private static void ValidateName(ProblemList problems, EnergyManagerDraft draft, ChargerLoadDraft load, string label)
    {
        if (string.IsNullOrWhiteSpace(load.Name))
        {
            problems.AddMissing(load, nameof(load.Name), $"{label}: name", "Still needed.");
        }
        else
        {
            problems.Require(EntryName.IsValid(load.Name), load, nameof(load.Name), $"{label}: name", NameText);
            problems.Require(
                draft.Loads.Find(other => other.Name == load.Name) == load, load, nameof(load.Name), $"{label}: name", "Another wallbox already has this name.");
        }
    }

    private static void ValidateSettings(ProblemList problems, ChargerLoadDraft load, string label, decimal minimumCurrent)
    {
        problems.Require(Enum.IsDefined(load.Mode), load, nameof(load.Mode), $"{label}: how it charges", "Choose how it charges.");
        problems.Require(
            Enum.IsDefined(load.WhenNoSurplus), load, nameof(load.WhenNoSurplus), $"{label}: without enough sun", "Choose what it does without enough sun.");
        problems.RequireNumber(load.Allowance >= 0m, load.Allowance, load, nameof(load.Allowance), $"{label}: help without sun", "Enter 0 or more.");
        problems.Require(load.Phases is 1 or 3, load, nameof(load.Phases), $"{label}: phases", "Choose 1 or 3.");
        problems.RequireNumber(
            load.MaximumCurrent is null || load.MaximumCurrent >= minimumCurrent, load.MaximumCurrent,
            load, nameof(load.MaximumCurrent), $"{label}: highest current",
            $"Enter {minimumCurrent:0.##} A or more. {(minimumCurrent > ChargerLoad.StandardMinimumCurrent ? "This wallbox offers no less." : "No wallbox offers less.")}");
        problems.Require(
            load.ReportingDelay >= TimeSpan.Zero && load.ReportingDelay <= ChargerLoad.MaximumReportingDelay,
            load, nameof(load.ReportingDelay), $"{label}: delay of its values", $"Enter 0 to {ChargerLoad.MaximumReportingDelay.TotalMinutes:0} minutes.");
        problems.Require(
            load.Circuit is not null || string.IsNullOrWhiteSpace(load.UnknownCircuit),
            load, nameof(load.Circuit), $"{label}: shared cable", $"There is no cable with the name '{load.UnknownCircuit}'. Choose another one.");
    }
}
