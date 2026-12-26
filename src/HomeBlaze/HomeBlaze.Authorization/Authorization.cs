using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Security;
using HomeBlaze.Authorization.Internal;
using HomeBlaze.Services;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry.Attributes;

namespace HomeBlaze.Authorization;

/// <summary>
/// The custom roles of the installation, in one subject the operator creates, for example <c>Files/Authorization.json</c>.
/// Built-in roles are not listed here. Only one may exist; with several, none is used.
/// </summary>
[Category("System")]
[Description("Custom roles that agents hold")]
[DisplayName("Authorization")]
[SubjectIcon("AdminPanelSettings")]
[SingleInstance]
[InterceptorSubject]
public partial class Authorization : IConfigurable, IIconProvider, IHiddenFromConnectors
{
    /// <summary>
    /// The custom roles by name, each reachable at the path of this subject followed by its name, see
    /// <see cref="NameRules"/> for the names. The dictionary is replaced as a whole; it must not be changed after it is
    /// assigned, as only an assignment gives principals a newly compiled policy.
    /// </summary>
    [Configuration]
    [InlinePaths]
    public partial IReadOnlyDictionary<string, Role> Roles { get; set; }

    /// <summary>
    /// Why this subject is not used, or null.
    /// </summary>
    [State]
    public partial string? Status { get; internal set; }

    /// <inheritdoc />
    public string IconName => "AdminPanelSettings";

    public Authorization()
    {
        Roles = new Dictionary<string, Role>(StringComparer.Ordinal);
        Status = null;
    }

    /// <summary>
    /// Adds a custom role without rules under <paramref name="name"/>, trimmed, in a new <see cref="Roles"/> dictionary,
    /// and writes the configuration.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The Authorization is not in the graph; the name is empty, cannot name a custom role (see
    /// <see cref="AuthorizationService.GetRoleNameError"/>) or names a role already; or
    /// the configuration was not or could not be written, in which case the role stays added.
    /// </exception>
    [Operation(Title = "Add Role", Description = "Adds a custom role without rules under the given name. Its rules are edited in its own dialog. Agents and roles that already name it get its rules.", Icon = "Add")]
    public Task AddRoleAsync(string name, [FromServices] RootManager rootManager) => RoleEdits.AddAsync(this, name, rootManager);

    /// <summary>
    /// Replaces <paramref name="role"/> by a new role with the given includes and rules under the same name in a new
    /// <see cref="Roles"/> dictionary, without writing the configuration.
    /// </summary>
    /// <returns>The new role, through which the next change is made.</returns>
    /// <exception cref="InvalidOperationException">
    /// This subject does not hold <paramref name="role"/> any more, such as after another edit, a rename, a delete or a
    /// reload of its file; or the role could not be used with them, such as for an include cycle. Nothing is changed then.
    /// </exception>
    public Role EditRole(
        Role role,
        IReadOnlyList<string> includes,
        IReadOnlyList<PermissionRule> allow,
        IReadOnlyList<PermissionRule> deny,
        AuthorizationService authorizationService) =>
        RoleEdits.Edit(this, role, includes, allow, deny, authorizationService);

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
