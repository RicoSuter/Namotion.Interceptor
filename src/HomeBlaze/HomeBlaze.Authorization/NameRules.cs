namespace HomeBlaze.Authorization;

/// <summary>
/// The rule for role names, built-in and custom: lowercase ASCII letters <c>a-z</c>, digits <c>0-9</c>,
/// <c>.</c>, <c>-</c> and <c>_</c>, starting with a letter or a digit, 1 to <see cref="MaximumLength"/> characters. Names
/// are compared ordinally.
/// </summary>
public static class NameRules
{
    /// <summary>The maximum length of a name.</summary>
    public const int MaximumLength = 64;

    /// <summary>The rule, as a person reads it.</summary>
    public static string RuleDescription { get; } =
        $"Use lowercase letters a-z, digits, '.', '-' or '_', starting with a letter or digit, at most {MaximumLength} characters.";

    /// <summary>Gets why <paramref name="name"/> breaks the rule, or null.</summary>
    /// <param name="name">The name.</param>
    /// <param name="kindOfName">What the name names in the message, such as <c>role name</c>.</param>
    public static string? GetNameError(string? name, string kindOfName)
    {
        if (string.IsNullOrEmpty(name))
        {
            return $"A {kindOfName} is required.";
        }

        return IsValid(name) ? null : $"The {kindOfName} is not valid. {RuleDescription}";
    }

    private static bool IsValid(string name)
    {
        if (name.Length > MaximumLength || !IsLetterOrDigit(name[0]))
        {
            return false;
        }

        foreach (var character in name)
        {
            if (!IsLetterOrDigit(character) && character is not ('.' or '-' or '_'))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsLetterOrDigit(char character) => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character);
}
