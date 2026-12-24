using HomeBlaze.Energy.Blazor.Editing.Drafts;

namespace HomeBlaze.Energy.Blazor.Editing.Validation;

/// <summary>Checks the general settings of a draft.</summary>
internal static class GeneralValidator
{
    // A browser also gives a date while its year is typed, such as the year 2 of 2026.
    private static readonly DateOnly EarliestStart = new(2000, 1, 1);

    /// <param name="draft">The draft.</param>
    /// <param name="today">The present day of the installation. The energy manager waits for a later start, but a year that is far away is a mistake.</param>
    public static IReadOnlyList<DraftProblem> Validate(EnergyManagerDraft draft, DateOnly today)
    {
        var problems = new ProblemList(EditSection.General);
        problems.Require(
            draft.SimulationStart is null || (draft.SimulationStart >= EarliestStart && draft.SimulationStart <= today.AddYears(1)),
            draft, nameof(draft.SimulationStart), "First day that counts", "Enter a day from 1 Jan 2000 until one year from today.");
        return problems.Problems;
    }
}
