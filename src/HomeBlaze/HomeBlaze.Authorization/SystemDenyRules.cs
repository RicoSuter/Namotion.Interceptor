using System.Collections.Immutable;
using Namotion.Interceptor.Authorization;

namespace HomeBlaze.Authorization;

/// <summary>
/// The deny rules compiled into every policy, whatever the roles allow.
/// </summary>
public static class SystemDenyRules
{
    private static readonly ImmutableArray<string> AccessControlTypes = [typeof(Authorization).FullName!, typeof(Role).FullName!, typeof(User).FullName!];

    // Everyone, administrators included.
    private static readonly PermissionRule SecretReads =
        new() { Tags = [MemberTags.Secret], Actions = [PermissionAction.Read, AuthorizationActions.History] };

    // They change only through their operations.
    private static readonly PermissionRule AccessControlWrites =
        new() { Types = AccessControlTypes, Actions = [PermissionAction.Write] };

    // Without the administrator setting.
    private static readonly PermissionRule PrivateUserDetails = new()
    {
        Types = [typeof(User).FullName!],
        Paths = ["**/" + nameof(User.Email), "**/" + nameof(User.LastLogin), "**/" + nameof(User.SignInLockedOutUntil)],
        Actions = AuthorizationActions.All
    };

    private static readonly PermissionRule AccessControlExecutesAndHistory =
        new() { Types = AccessControlTypes, Actions = [AuthorizationActions.Execute, AuthorizationActions.History] };

    private static readonly PermissionRule ConfigurationWrites =
        new() { Tags = [MemberTags.Configuration], Actions = [PermissionAction.Write] };

    private static readonly PermissionRule AdministrationExecutes =
        new() { Tags = [MemberTags.Administration], Actions = [AuthorizationActions.Execute] };

    private static readonly PermissionRule SubjectsWrites =
        new() { Tags = [MemberTags.Subjects], Actions = [PermissionAction.Write] };

    // Unattended or anonymous: agents, automations, MCP clients and visitors.
    private static readonly PermissionRule AccountState = new()
    {
        Types = [typeof(User).FullName!],
        Paths = ["**/" + nameof(User.MustChangePassword), "**/" + nameof(User.IsLocked), "**/" + nameof(User.HasKey)],
        Actions = AuthorizationActions.All
    };

    private static readonly PermissionRule ConfirmationExecutes =
        new() { Tags = [MemberTags.RequiresConfirmation], Actions = [AuthorizationActions.Execute] };

    private static readonly PermissionRule AgentsAllActions =
        new() { Types = [typeof(IAgentPrincipal).FullName!], Actions = AuthorizationActions.All };

    // Agents, automations and MCP clients.
    private static readonly PermissionRule UserInterfaceExecutes =
        new() { Tags = [MemberTags.RequiresUserInterface], Actions = [AuthorizationActions.Execute] };

    // Visitors.
    private static readonly PermissionRule AccessControlAllActions =
        new() { Tags = [MemberTags.AccessControl], Actions = AuthorizationActions.All };

    // Named by its full name, as HomeBlaze.Authorization does not reference HomeBlaze.Storage.
    private static readonly PermissionRule PageEditingExecutes = new()
    {
        Types = ["HomeBlaze.Storage.Files.MarkdownFile"],
        Paths = ["**/ReplaceText", "**/ReplaceContent"],
        Actions = [AuthorizationActions.Execute]
    };

    private static readonly ImmutableArray<PermissionRule> Administrator = [SecretReads, AccessControlWrites];

    private static readonly ImmutableArray<PermissionRule> Person =
    [
        .. Administrator,
        PrivateUserDetails,
        AccessControlExecutesAndHistory,
        ConfigurationWrites,
        AdministrationExecutes,
        SubjectsWrites
    ];

    private static readonly ImmutableArray<PermissionRule> NonHuman =
        [.. Person, AccountState, ConfirmationExecutes, AgentsAllActions, UserInterfaceExecutes];

    private static readonly ImmutableArray<PermissionRule> Anonymous =
        [.. Person, AccountState, ConfirmationExecutes, AgentsAllActions, AccessControlAllActions, PageEditingExecutes];

    /// <summary>
    /// Gets the deny rules compiled into every policy of <paramref name="kind"/> without the administrator setting, see
    /// <see cref="ForAdministrator"/>, whatever the roles allow. Every kind: secrets are never read nor their history; the
    /// authorization, roles and users are never written, run or their history read; the private details of users (email,
    /// last sign-in, sign-in blocked until) are denied every action; and configuration and the members that hold subjects
    /// are never written, and administration operations never run. Agents, automations, MCP clients and visitors
    /// additionally are denied every action on the account state of users (must change password, locked, has a key) and
    /// on agents (see <see cref="IAgentPrincipal"/>), and never run operations that require confirmation. Agents,
    /// automations and MCP clients never run operations that require a user interface; visitors are denied every action
    /// on the members tagged <see cref="MemberTags.AccessControl"/> and never run Replace Text and Replace Content of a
    /// Markdown page.
    /// </summary>
    public static ImmutableArray<PermissionRule> For(PrincipalKind kind) => kind switch
    {
        PrincipalKind.NonHuman => NonHuman,
        PrincipalKind.Person => Person,
        PrincipalKind.Anonymous => Anonymous,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
    };

    /// <summary>
    /// Gets the deny rules compiled into the policy of a signed-in person with the administrator setting, whatever their
    /// roles allow: secrets are never read nor their history, and the authorization, roles and users are never written,
    /// as they change only through their operations.
    /// </summary>
    public static ImmutableArray<PermissionRule> ForAdministrator() => Administrator;
}
