namespace HomeBlaze.Authorization.Abstractions;

/// <summary>
/// Whether a user may act through a principal holding some roles, such as chat with an agent or assign the roles to a
/// user, and when not, what is missing. A refusal of a non-empty set of roles names a missing role or role with deny rules.
/// </summary>
/// <param name="IsAllowed">Whether the user may act through the principal.</param>
/// <param name="MissingRoles">The given roles the user does not hold, counting the roles they include, in the given order; empty for a full administrator.</param>
/// <param name="MissingRolesWithDenyRules">The roles of the user with deny rules, or whose rules are unknown, that the given roles, counting the roles they include, lack, ordered by name.</param>
public readonly record struct ActThroughResult(bool IsAllowed, IReadOnlyList<string> MissingRoles, IReadOnlyList<string> MissingRolesWithDenyRules)
{
    /// <summary>The result that allows acting through the principal and names nothing as missing.</summary>
    public static ActThroughResult Allowed { get; } = new(true, [], []);

    /// <summary>Gets a refusal that names every one of <paramref name="roles"/> as missing, such as for a user who holds no role.</summary>
    public static ActThroughResult Refuse(IReadOnlyCollection<string> roles) => new(false, [.. roles], []);

    /// <summary>
    /// Gets the refusal: <paramref name="missingRolesText"/> followed by the missing roles when roles are missing, otherwise
    /// <paramref name="missingRolesWithDenyRulesText"/> followed by the missing roles with deny rules; null when allowed, or
    /// for a refused empty set, which names nothing.
    /// </summary>
    public string? GetRefusal(string missingRolesText, string missingRolesWithDenyRulesText)
    {
        if (IsAllowed)
        {
            return null;
        }

        return FormatRefusal(missingRolesText, MissingRoles) ?? FormatRefusal(missingRolesWithDenyRulesText, MissingRolesWithDenyRules);
    }

    /// <summary>Gets <paramref name="text"/> followed by <paramref name="roles"/>, or null when <paramref name="roles"/> is empty.</summary>
    public static string? FormatRefusal(string text, IReadOnlyList<string> roles) =>
        roles.Count > 0 ? $"{text} {string.Join(", ", roles)}." : null;
}
