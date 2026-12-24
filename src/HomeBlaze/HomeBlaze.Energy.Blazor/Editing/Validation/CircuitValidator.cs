using HomeBlaze.Energy.Blazor.Editing.Drafts;
using HomeBlaze.Energy.Configuration;

namespace HomeBlaze.Energy.Blazor.Editing.Validation;

/// <summary>Checks the shared cables of a draft.</summary>
internal static class CircuitValidator
{
    public static IReadOnlyList<DraftProblem> Validate(EnergyManagerDraft draft)
    {
        var problems = new ProblemList(EditSection.Cables);
        foreach (var (index, circuit) in draft.Circuits.Index())
        {
            var label = SiteValidator.GetLabel("Shared cable", index, draft.Circuits.Count);
            if (string.IsNullOrWhiteSpace(circuit.Name))
            {
                problems.AddMissing(circuit, nameof(circuit.Name), $"{label}: name", "Still needed.");
            }
            else
            {
                problems.Require(EntryName.IsValid(circuit.Name), circuit, nameof(circuit.Name), $"{label}: name", LoadValidator.NameText);
                problems.Require(
                    draft.Circuits.Find(other => other.Name == circuit.Name) == circuit,
                    circuit, nameof(circuit.Name), $"{label}: name", "Another cable already has this name.");
            }

            problems.RequireNumber(circuit.MaximumCurrent is null or >= 0m, circuit.MaximumCurrent, circuit, nameof(circuit.MaximumCurrent), $"{label}: current", "Enter 0 or more.");
            problems.RequireNumber(circuit.MaximumPower is null or >= 0m, circuit.MaximumPower, circuit, nameof(circuit.MaximumPower), $"{label}: power", "Enter 0 or more.");
            ValidateParent(problems, draft, circuit, label);
        }

        return problems.Problems;
    }

    private static void ValidateParent(ProblemList problems, EnergyManagerDraft draft, CircuitDraft circuit, string label)
    {
        problems.Require(
            circuit.Parent is not null || string.IsNullOrWhiteSpace(circuit.UnknownParent),
            circuit, nameof(circuit.Parent), $"{label}: larger cable", $"There is no cable with the name '{circuit.UnknownParent}'. Choose another one.");
        problems.Require(
            !IsOwnParent(draft, circuit), circuit, nameof(circuit.Parent), $"{label}: larger cable", "This cable cannot branch off from itself. Choose another one.");
    }

    private static bool IsOwnParent(EnergyManagerDraft draft, CircuitDraft circuit)
    {
        // More steps up than there are cables can only be a loop, which the cable does not have to be a part of.
        var current = circuit.Parent;
        for (var step = 0; step <= draft.Circuits.Count && current is not null; step++)
        {
            current = current.Parent;
        }

        return current is not null;
    }
}
