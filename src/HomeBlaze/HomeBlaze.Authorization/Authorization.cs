using System.ComponentModel;
using System.Globalization;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Security;
using HomeBlaze.Authorization.Internal;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Attributes;

namespace HomeBlaze.Authorization;

/// <summary>
/// The roles and the users of the installation, in one subject the operator creates, for example
/// <c>Files/Authorization.json</c>. Only one may exist; with several, none is used.
/// </summary>
[Category("System")]
[Description("Roles and users that grant people, agents, automations and MCP clients access to the subjects")]
[DisplayName("Authorization")]
[SubjectIcon("AdminPanelSettings")]
[SingleInstance]
[InterceptorSubject]
public partial class Authorization : IConfigurable, IIconProvider, IHiddenFromConnectors
{
    /// <summary>
    /// The built-in roles, then the custom roles, by name, each reachable at the path of this subject followed by its name.
    /// The custom roles are loaded from the authentication database and never saved with this subject; replaced as a
    /// whole by <see cref="ReplaceRoles"/>.
    /// </summary>
    [State]
    [InlinePaths]
    public partial IReadOnlyDictionary<string, Role> Roles { get; internal set; }

    /// <summary>
    /// The users by user name, including the built-in users. Loaded from the authentication database and
    /// never saved with this subject; set by <see cref="ReplaceUsers"/>.
    /// </summary>
    [State]
    public partial IReadOnlyDictionary<string, User> Users { get; internal set; }

    /// <summary>
    /// Why this subject is not used, or null.
    /// </summary>
    [State]
    public partial string? Status { get; internal set; }

    /// <inheritdoc />
    public string IconName => "AdminPanelSettings";

    public Authorization()
    {
        Roles = CreateRoles([]);
        Users = new Dictionary<string, User>(StringComparer.Ordinal);
        Status = null;
    }

    /// <summary>
    /// Replaces the roles with the built-in roles followed by the custom <paramref name="roles"/>, building a
    /// <see cref="Role"/> per entry, in one assignment. Called by the role store after a committed change; nothing else
    /// changes the roles.
    /// </summary>
    public void ReplaceRoles(IReadOnlyCollection<AuthorizationRole> roles)
    {
        ArgumentNullException.ThrowIfNull(roles);
        Roles = CreateRoles(roles);
    }

    // A custom role with the name of a built-in role, which the role store refuses, never replaces the built-in entry.
    private static Dictionary<string, Role> CreateRoles(IReadOnlyCollection<AuthorizationRole> customRoles)
    {
        var roles = new Dictionary<string, Role>(BuiltInRoles.All.Length + customRoles.Count, StringComparer.Ordinal);
        foreach (var role in BuiltInRoles.All)
        {
            roles[role.Name] = new Role
            {
                Includes = [.. role.Includes],
                Allow = [.. role.Allow],
                Deny = [.. role.Deny],
                IsBuiltIn = true,
                Description = BuiltInRoles.GetDescription(role.Name)
            };
        }

        foreach (var role in customRoles)
        {
            roles.TryAdd(role.Name, new Role { Includes = [.. role.Includes], Allow = [.. role.Allow], Deny = [.. role.Deny] });
        }

        return roles;
    }

    /// <summary>
    /// Sets the users to <paramref name="users"/>: a user whose name is shown already keeps its <see cref="User"/> and
    /// takes the new values, and <see cref="Users"/> is assigned a new dictionary only when the user names change.
    /// Called by the user store after a committed change; nothing else changes the users.
    /// </summary>
    public void ReplaceUsers(IReadOnlyCollection<UserSnapshot> users)
    {
        ArgumentNullException.ThrowIfNull(users);

        // An administrator acts on the User instances a dialog read, so a change of another user must not replace them.
        var current = Users;
        var hasSameNames = current.Count == users.Count;
        foreach (var user in users)
        {
            if (current.TryGetValue(user.UserName, out var existing))
            {
                existing.Update(user);
            }
            else
            {
                hasSameNames = false;
            }
        }

        if (hasSameNames)
        {
            return;
        }

        var replaced = new Dictionary<string, User>(users.Count, StringComparer.Ordinal);
        foreach (var user in users)
        {
            replaced[user.UserName] = current.GetValueOrDefault(user.UserName) ?? User.Create(user);
        }

        Users = replaced;
    }

    /// <summary>
    /// Adds a custom role without rules under <paramref name="name"/>, trimmed, through the <see cref="IRoleStore"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The Authorization is not in the graph, the name is empty, or the store refused the role, such as for a name that
    /// cannot name a custom role (see <see cref="AuthorizationService.GetRoleNameError"/>) or names a role already.
    /// </exception>
    [Operation(Title = "Add Role", Description = "Adds a custom role without rules under the given name. Its rules are edited in its own dialog. Agents, automations and roles that already name it get its rules.", Icon = "Add", RequiresAdministration = true)]
    public Task AddRoleAsync(string name, [FromServices] IRoleStore roleStore, CancellationToken cancellationToken) =>
        RoleEdits.AddAsync(this, name, roleStore, cancellationToken);

    /// <summary>Adds a user holding <paramref name="roles"/> and returns their initial password.</summary>
    [Operation(Title = "Add User", Description = "Adds a user with an initial password, shown next, with which they sign in once to choose their own.", Icon = "PersonAdd", RequiresAdministration = true)]
    public async Task<OneTimeSecret> AddUserAsync(
        [FromServices] IUserAdministration administration,
        string userName,
        string? email,
        [OperationParameter(Editor = AuthorizationParameterEditors.RoleNames)] string[] roles,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(administration);
        ArgumentNullException.ThrowIfNull(roles);

        var result = await administration.AddUserAsync(userName, email, roles, cancellationToken);
        User.ThrowIfRefused(result);
        return CreateInitialPasswordSecret(userName.Trim(), result.InitialPassword!);
    }

    internal static OneTimeSecret CreateInitialPasswordSecret(string userName, string initialPassword) =>
        new(
            $"Initial password for {userName}",
            string.Create(CultureInfo.InvariantCulture,
                $"Pass this password on to {userName} in a safe way; it is shown only now. They sign in with their user name and this password within {UserChangeResult.InitialPasswordLifetime.TotalHours:0} hours and then must choose their own password."),
            initialPassword);

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
