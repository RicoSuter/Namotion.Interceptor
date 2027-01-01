using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Authorization;
using HomeBlaze.Authorization;

namespace HomeBlaze.Authentication.Roles;

/// <summary>
/// The custom roles that a fresh installation starts with: the recipes that need the opt-in tags and the page editing
/// operations, which no built-in role covers. They are saved as ordinary custom roles, so an administrator edits, renames
/// or deletes them like any other. They are seeded again at the next start while no custom role exists, so deleting all
/// custom roles brings them back.
/// </summary>
internal static class StarterRoles
{
    private const string MarkdownFileType = "HomeBlaze.Storage.Files.MarkdownFile";

    private static readonly string[] PageEditingPaths = ["**/ReplaceText", "**/ReplaceContent"];

    /// <summary>Gets the starter roles. A stored role has no description, so the documentation says what each one is for.</summary>
    internal static IReadOnlyList<AuthorizationRole> All { get; } =
    [
        new AuthorizationRole
        {
            Name = "page-editor",
            Allow = [new PermissionRule { Paths = [.. PageEditingPaths], Types = [MarkdownFileType], Actions = [PermissionAction.Read, AuthorizationActions.Execute] }]
        },
        new AuthorizationRole
        {
            Name = "no-page-editing",
            Deny = [new PermissionRule { Paths = [.. PageEditingPaths], Types = [MarkdownFileType], Actions = [AuthorizationActions.Execute] }]
        },
        new AuthorizationRole
        {
            Name = "agent-chat",
            Allow = [new PermissionRule { Tags = [MemberTags.AgentChat], Actions = [PermissionAction.Read, AuthorizationActions.Execute] }]
        },
        new AuthorizationRole
        {
            Name = "log-reader",
            Allow = [new PermissionRule { Tags = [MemberTags.Unfiltered], Actions = [PermissionAction.Read, AuthorizationActions.Execute] }]
        },
        new AuthorizationRole
        {
            Name = "security-auditor",
            Allow = [new PermissionRule { Tags = [MemberTags.AccessControl], Actions = [PermissionAction.Read] }]
        }
    ];

    /// <summary>
    /// Saves <see cref="All"/> when <paramref name="roleStore"/> holds no custom role, and does nothing otherwise. A role
    /// that cannot be saved is logged, and never stops the start.
    /// </summary>
    internal static async Task SeedAsync(RoleStore roleStore, ILogger logger, CancellationToken cancellationToken)
    {
        if (roleStore.GetCustomRoles().Count > 0)
        {
            return;
        }

        foreach (var role in All)
        {
            try
            {
                var result = await roleStore.SaveRoleAsync(null, null, role, null, cancellationToken);
                if (!result.Succeeded)
                {
                    logger.LogWarning("The starter role {RoleName} could not be saved: {Error}", role.Name, result.Error);
                }
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "The starter role {RoleName} could not be saved.", role.Name);
            }
        }
    }
}
