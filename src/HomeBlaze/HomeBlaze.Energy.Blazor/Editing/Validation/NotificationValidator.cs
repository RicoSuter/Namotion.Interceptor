using HomeBlaze.Energy.Blazor.Editing.Drafts;

namespace HomeBlaze.Energy.Blazor.Editing.Validation;

/// <summary>Checks who gets the messages of a draft.</summary>
internal static class NotificationValidator
{
    /// <param name="draft">The draft.</param>
    public static IReadOnlyList<DraftProblem> Validate(EnergyManagerDraft draft)
    {
        var problems = new ProblemList(EditSection.Notifications);
        if (draft.HasOwnTargets && draft.NotificationTargets.Count == 0)
        {
            // Saved without any, everybody would get them.
            problems.AddMissing(draft, nameof(draft.HasOwnTargets), "Who gets the messages", "Choose at least one.");
        }

        return problems.Problems;
    }
}
