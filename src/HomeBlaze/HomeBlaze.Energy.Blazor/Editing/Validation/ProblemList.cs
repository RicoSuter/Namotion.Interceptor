using HomeBlaze.Energy.Blazor.Editing.Drafts;
using HomeBlaze.Energy.Blazor.Editing.Fields;
using HomeBlaze.Energy.Blazor.Editing.Fields.Numbers;

namespace HomeBlaze.Energy.Blazor.Editing.Validation;

/// <summary>Collects the problems of a section.</summary>
/// <param name="section">The section that all added problems belong to.</param>
internal sealed class ProblemList(EditSection section)
{
    private readonly List<DraftProblem> _problems = [];

    /// <summary>The section that all added problems belong to.</summary>
    public EditSection Section { get; } = section;

    public IReadOnlyList<DraftProblem> Problems => _problems;

    public void Add(DraftItem item, string setting, string label, string text) =>
        _problems.Add(new DraftProblem(item, setting, Section, label, text, IsMissing: false));

    public void AddMissing(DraftItem item, string setting, string label, string text) =>
        _problems.Add(new DraftProblem(item, setting, Section, label, text, IsMissing: true));

    /// <summary>Adds a problem unless the condition is met and the number is low enough to calculate with.</summary>
    public void RequireNumber(bool isValid, decimal? value, DraftItem item, string setting, string label, string text)
    {
        if (RequireCalculable(value, item, setting, label))
        {
            Require(isValid, item, setting, label, text);
        }
    }

    /// <summary>Adds a problem when a number is too large to calculate with, and returns whether it is not.</summary>
    public bool RequireCalculable(decimal? value, DraftItem item, string setting, string label)
    {
        var isCalculable = value is null || NumberText.IsCalculable(value.Value);
        Require(isCalculable, item, setting, label, "This number is too large.");
        return isCalculable;
    }

    /// <summary>Adds a problem unless the condition is met.</summary>
    public void Require(bool isValid, DraftItem item, string setting, string label, string text)
    {
        if (!isValid)
        {
            Add(item, setting, label, text);
        }
    }
}
