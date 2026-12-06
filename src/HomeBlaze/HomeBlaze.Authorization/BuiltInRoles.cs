using System.Collections.Immutable;
using Namotion.Interceptor.Authorization;

namespace HomeBlaze.Authorization;

/// <summary>
/// The roles defined in code, always available and not editable. Their names are reserved for custom roles.
/// </summary>
public static class BuiltInRoles
{
    /// <summary>The name of the built-in role <see cref="Reader"/>; see <see cref="GetDescription"/>.</summary>
    public const string ReaderName = "reader";

    /// <summary>The name of the built-in role <see cref="Operator"/>; see <see cref="GetDescription"/>.</summary>
    public const string OperatorName = "operator";

    /// <summary>The name of the built-in role <see cref="Agent"/>; see <see cref="GetDescription"/>.</summary>
    public const string AgentName = "agent";

    /// <summary>The name of the built-in role <see cref="Everything"/>; see <see cref="GetDescription"/>.</summary>
    public const string EverythingName = "everything";

    /// <summary>
    /// The built-in role <see cref="ReaderName"/>; <see cref="GetDescription"/> says what it allows. The system rules still apply, see <see cref="SystemRules"/>.
    /// </summary>
    private static AuthorizationRole Reader { get; } = new()
    {
        Name = ReaderName,
        // Without selectors a rule matches every member, also one without a marker, such as a derived title.
        Allow =
        [
            new PermissionRule { Actions = [PermissionAction.Read, AuthorizationActions.History] },
            new PermissionRule { Tags = [MemberTags.Query], Actions = [AuthorizationActions.Execute] }
        ]
    };

    /// <summary>
    /// The built-in role <see cref="OperatorName"/>; <see cref="GetDescription"/> says what it allows. The system rules still apply, see <see cref="SystemRules"/>.
    /// </summary>
    private static AuthorizationRole Operator { get; } = new()
    {
        Name = OperatorName,
        Includes = [ReaderName],
        Allow =
        [
            new PermissionRule { Actions = [PermissionAction.Write] },
            new PermissionRule { Tags = [MemberTags.Operation], Actions = [AuthorizationActions.Execute] }
        ]
    };

    /// <summary>
    /// The built-in role <see cref="AgentName"/>; <see cref="GetDescription"/> says what it allows. The system rules still apply, see <see cref="SystemRules"/>.
    /// </summary>
    private static AuthorizationRole Agent { get; } = new()
    {
        Name = AgentName,
        Includes = [OperatorName],
        // Edit is asked only on the content of a page, so the rule needs no selector.
        Allow = [new PermissionRule { Actions = [AuthorizationActions.Edit] }]
    };

    /// <summary>
    /// The built-in role <see cref="EverythingName"/>; <see cref="GetDescription"/> says what it allows. The system rules still apply, see <see cref="SystemRules"/>.
    /// </summary>
    private static AuthorizationRole Everything { get; } = new()
    {
        Name = EverythingName,
        // Without selectors a rule matches every member, also one of a subject whose paths cannot be listed.
        Allow = [new PermissionRule { Actions = AuthorizationActions.All }]
    };

    /// <summary>All built-in roles.</summary>
    public static ImmutableArray<AuthorizationRole> All { get; } = [Reader, Operator, Agent, Everything];

    /// <summary>Gets what the built-in role named <paramref name="name"/> allows, for people to read, or null for another name.</summary>
    public static string? GetDescription(string name) => name switch
    {
        ReaderName => "Reads every member and its history and executes queries.",
        OperatorName => $"Includes {ReaderName}, writes every member and executes operations.",
        AgentName => $"Includes {OperatorName} and edits pages: their text and their layout blocks.",
        EverythingName => "Allows every action on every member.",
        _ => null
    };

    /// <summary>Gets whether the name is the name of a built-in role.</summary>
    public static bool IsBuiltIn(string name) =>
        string.Equals(name, ReaderName, StringComparison.Ordinal) ||
        string.Equals(name, OperatorName, StringComparison.Ordinal) ||
        string.Equals(name, AgentName, StringComparison.Ordinal) ||
        string.Equals(name, EverythingName, StringComparison.Ordinal);
}
