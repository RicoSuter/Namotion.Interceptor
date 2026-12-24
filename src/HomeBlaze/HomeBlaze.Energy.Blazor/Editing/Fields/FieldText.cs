using HomeBlaze.Energy.Blazor.Editing.Validation;

namespace HomeBlaze.Energy.Blazor.Editing.Fields;

/// <summary>The text below a field. Something missing or unusual is no mistake, so it is said there and not as an error.</summary>
internal static class FieldText
{
    public static string? GetHelp(DraftProblem? problem, string? help, string? hint = null)
    {
        var notice = problem is { IsMissing: true } ? problem.Text : hint;
        return notice is null ? help : $"{notice} {help}".TrimEnd();
    }

    /// <param name="problem">The problem of the field, or null.</param>
    /// <param name="hint">What is unusual, or null.</param>
    /// <param name="isShort">Whether its content is always short, such as a number, so that the field is not as wide as the dialog.</param>
    public static string? GetClass(DraftProblem? problem, string? hint = null, bool isShort = false) =>
        string.Join(' ', problem is { IsMissing: true } || hint is not null ? "energy-field-notice" : null, isShort ? "energy-field-short" : null).Trim();
}
