using System.Buffers;
using System.Globalization;

namespace HomeBlaze.Components.Dialogs;

/// <summary>
/// How the create subject dialog asks for the name of the new subject.
/// </summary>
/// <param name="Label">The label of the name field, which the error messages also name the field by.</param>
/// <param name="Suffix">A fixed suffix shown after the name, such as ".json", or an empty string.</param>
/// <param name="ExistingNames">The names that are already used, with or without the suffix. The dialog rejects them.</param>
public sealed record SubjectNameOptions(string Label, string Suffix, IReadOnlyCollection<string> ExistingNames)
{
    // The Windows set on every platform, because a folder on Linux is often shared with Windows;
    // Path.GetInvalidFileNameChars() has only '/' and NUL there.
    private static readonly SearchValues<char> InvalidFileNameCharacters =
        SearchValues.Create([.. Enumerable.Range(0, 32).Select(code => (char)code), '"', '<', '>', '|', ':', '*', '?', '\\', '/']);

    /// <summary>
    /// A rule that a name must fit in addition, or null when there is none. It gets the name without surrounding
    /// whitespace and returns the error message, or null when the name fits.
    /// </summary>
    public Func<string, string?>? Rule { get; init; }

    /// <summary>
    /// Validates a name, ignoring surrounding whitespace: it must not be empty, must fit the <see cref="Rule"/>,
    /// must be usable as a file name on every platform and must not equal an existing name, with or without the suffix,
    /// ignoring case.
    /// </summary>
    /// <returns>The error message, or null when the name is valid.</returns>
    public string? Validate(string? name)
    {
        var trimmedName = (name ?? "").Trim();
        if (trimmedName.Length == 0)
        {
            return $"{Label} is required";
        }

        // Before the check for a file name, so that a name with a character that neither allows gets the message
        // that says what a valid name is.
        if (Rule?.Invoke(trimmedName) is { } ruleError)
        {
            return ruleError;
        }

        if (trimmedName.AsSpan().ContainsAny(InvalidFileNameCharacters))
        {
            return $"{Label} contains invalid characters";
        }

        if (IsTaken(trimmedName))
        {
            return $"This {GetLabelWithinSentence()} is already used";
        }

        return null;
    }

    /// <summary>
    /// Suggests a name for a new subject of the type: the class name, with a number from 2 appended while it is taken.
    /// </summary>
    public string SuggestName(Type type)
    {
        var name = type.Name;
        for (var number = 2; IsTaken(name); number++)
        {
            name = type.Name + number;
        }

        return name;
    }

    /// <summary>
    /// Suggests a name for a new subject that represents a found device: <paramref name="preferredName"/> without
    /// surrounding whitespace, with a space and a number from 2 appended while it is taken, when it has no control or
    /// Unicode format characters, does not start with a dot and <see cref="Validate"/> accepts it; otherwise
    /// <see cref="SuggestName(Type)"/>.
    /// </summary>
    public string SuggestName(string preferredName, Type type)
    {
        var trimmedName = preferredName.Trim();
        if (!IsPlainName(trimmedName))
        {
            return SuggestName(type);
        }

        var name = trimmedName;
        for (var number = 2; IsTaken(name); number++)
        {
            name = trimmedName + " " + number.ToString(CultureInfo.InvariantCulture);
        }

        return Validate(name) is null ? name : SuggestName(type);
    }

    /// <summary>
    /// Whether a name that a device announced shows as what it reads: format characters such as U+202E reorder
    /// the text around them, and a leading dot hides the file.
    /// </summary>
    private static bool IsPlainName(string name)
    {
        if (name.StartsWith('.'))
        {
            return false;
        }

        foreach (var character in name)
        {
            if (char.IsControl(character) || CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.Format)
            {
                return false;
            }
        }

        return true;
    }

    private bool IsTaken(string name)
    {
        var nameWithSuffix = name + Suffix;
        foreach (var existingName in ExistingNames)
        {
            if (string.Equals(existingName, name, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(existingName, nameWithSuffix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private string GetLabelWithinSentence()
    {
        // A label that starts with an acronym, such as "URL name", keeps its capitals.
        var startsWithAcronym = Label.Length > 1 && char.IsUpper(Label[1]);
        return Label.Length == 0 || startsWithAcronym
            ? Label
            : char.ToLowerInvariant(Label[0]) + Label[1..];
    }
}
