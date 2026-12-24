using HomeBlaze.Energy.Blazor.Editing.Validation;
using MudBlazor;

namespace HomeBlaze.Energy.Blazor.Editing;

/// <summary>Describes the sections of the dialog, with the headings of the documentation.</summary>
internal static class EditSections
{
    /// <summary>All sections in their order.</summary>
    public static readonly EditSection[] All = Enum.GetValues<EditSection>();

    /// <summary>Whether an energy manager works only after the owner has filled in something here.</summary>
    public static bool IsRequired(EditSection section) => section <= EditSection.Prices;

    public static string GetTitle(EditSection section) => section switch
    {
        EditSection.House => "Your house",
        EditSection.Wallboxes => "Your wallboxes",
        EditSection.Prices => "Your prices",
        EditSection.Cables => "Shared cables",
        EditSection.WaitingTimes => "Waiting times",
        EditSection.Notifications => "Notifications",
        _ => "General"
    };

    /// <summary>What the state of a section is called, with its icon.</summary>
    /// <param name="section">The section.</param>
    /// <param name="problems">All problems of the draft.</param>
    /// <param name="isContradicted">Whether the devices show now that a setting of the section is probably wrong.</param>
    public static (string Icon, Color Color, string Text) GetState(EditSection section, IReadOnlyList<DraftProblem> problems, bool isContradicted)
    {
        var ofSection = problems.Where(problem => problem.Section == section).ToArray();
        if (Array.Exists(ofSection, problem => !problem.IsMissing))
        {
            return (Icons.Material.Filled.Error, Color.Error, "has a mistake");
        }

        if (ofSection.Length > 0)
        {
            return (Icons.Material.Outlined.Circle, Color.Warning, "something is still needed");
        }

        if (isContradicted)
        {
            return (Icons.Material.Outlined.Help, Color.Warning, "please check");
        }

        return IsRequired(section)
            ? (Icons.Material.Filled.CheckCircle, Color.Success, "complete")
            : (Icons.Material.Outlined.Tune, Color.Default, "optional");
    }
}
