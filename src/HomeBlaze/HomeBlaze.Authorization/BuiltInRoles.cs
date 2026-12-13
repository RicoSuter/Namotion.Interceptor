using System.Collections.Immutable;
using Namotion.Interceptor.Authorization;

namespace HomeBlaze.Authorization;

/// <summary>
/// The roles defined in code, always available and not editable. Their names are reserved for custom roles. They never
/// cover a member with an opt-in tag, see <see cref="MemberTags.OptIn"/>.
/// </summary>
public static class BuiltInRoles
{
    /// <summary>The name of the built-in role <see cref="Reader"/>; see <see cref="GetDescription"/>.</summary>
    public const string ReaderName = "reader";

    /// <summary>The name of the built-in role <see cref="Operator"/>; see <see cref="GetDescription"/>.</summary>
    public const string OperatorName = "operator";

    /// <summary>
    /// The built-in role <see cref="ReaderName"/>; <see cref="GetDescription"/> says what it allows. The system rules still apply, see <see cref="SystemRules"/>.
    /// </summary>
    private static AuthorizationRole Reader { get; } = new()
    {
        Name = ReaderName,
        // Without selectors an allow rule covers every member without an opt-in tag, also one without a marker, such as a
        // derived title.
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

    /// <summary>All built-in roles.</summary>
    public static ImmutableArray<AuthorizationRole> All { get; } = [Reader, Operator];

    /// <summary>Gets what the built-in role named <paramref name="name"/> allows, for people to read, or null for another name.</summary>
    public static string? GetDescription(string name) => name switch
    {
        ReaderName => "Reads every member and its history and executes queries other than the unfiltered ones, except members with an opt-in tag.",
        OperatorName => $"Includes {ReaderName}, writes every member and executes operations, except members with an opt-in tag.",
        _ => null
    };

    /// <summary>Gets whether the name is the name of a built-in role.</summary>
    public static bool IsBuiltIn(string name) => name is ReaderName or OperatorName;
}
