using HomeBlaze.Authorization.Internal;
using Namotion.Interceptor.Authorization;

namespace HomeBlaze.Authorization;

/// <summary>
/// What one version of the roles knows about a principal holding a set of roles of a <see cref="PrincipalKind"/>, with or
/// without the administrator setting: its policy, role closure, roles with deny rules and whether it is a full
/// administrator, all from the same version, see <see cref="AuthorizationServiceRoleExtensions.GetPrincipal"/>. Its
/// answers never change; it creates its <see cref="PrincipalPermissions"/> when first asked and keeps them. Thread-safe.
/// </summary>
public sealed class PrincipalPolicy
{
    private readonly AuthorizationSnapshot _snapshot;

    private PrincipalPermissions? _permissions;

    internal PrincipalPolicy(
        AuthorizationSnapshot snapshot,
        AuthorizationResult result,
        PrincipalKind kind,
        bool isAdministrator,
        IReadOnlySet<string> roleClosure,
        IReadOnlySet<string> rolesWithDenyRules)
    {
        _snapshot = snapshot;
        Policy = result.Policy;
        Error = result.Error;
        Kind = kind;
        IsAdministrator = isAdministrator;
        RoleClosure = roleClosure;
        RolesWithDenyRules = rolesWithDenyRules;
    }

    /// <summary>
    /// The policy of the principal, or <see cref="AuthorizationPolicy.DenyAll"/> when <see cref="Error"/> is set. With
    /// <see cref="IsAdministrator"/>, every action on every member that neither the deny rules of the roles nor
    /// <see cref="SystemRules.ForAdministrator"/> deny; otherwise what the roles allow and <see cref="SystemRules.For"/>
    /// does not deny.
    /// </summary>
    public AuthorizationPolicy Policy { get; }

    /// <summary>Why the roles do not compile into a policy, or null, see <see cref="AuthorizationService.GetPolicy(IReadOnlyCollection{string}, PrincipalKind)"/>.</summary>
    public string? Error { get; }

    /// <summary>The kind of the principal, which selected the system rules of <see cref="Policy"/> without <see cref="IsAdministrator"/>.</summary>
    public PrincipalKind Kind { get; }

    /// <summary>
    /// Whether the principal is a signed-in person with the administrator setting, as the caller read it from the user
    /// store; only a <see cref="PrincipalKind.Person"/> has it.
    /// </summary>
    public bool IsAdministrator { get; }

    /// <summary>
    /// The roles of the principal and every role they include, directly or through other roles. A name without a role is
    /// kept as given.
    /// </summary>
    public IReadOnlySet<string> RoleClosure { get; }

    /// <summary>
    /// The names among <see cref="RoleClosure"/> of the roles that have a deny rule of their own, and of the names without
    /// a usable role, whose rules are unknown. The <see cref="SystemRules"/> are not roles and never count. See
    /// <see cref="RoleDelegation"/> for what they bind.
    /// </summary>
    public IReadOnlySet<string> RolesWithDenyRules { get; }

    /// <summary>
    /// Whether the principal is a full administrator: it has <see cref="IsAdministrator"/> and its roles compile, so that a
    /// set naming an unknown or broken role, whose policy denies everything, never counts.
    /// </summary>
    public bool IsFullAdministrator => IsAdministrator && Error is null;

    /// <summary>
    /// Gets the role closure of <paramref name="roleNames"/>, as <see cref="RoleClosure"/> is built, from the same version
    /// of the roles as this policy.
    /// </summary>
    public IReadOnlySet<string> GetRoleClosure(IReadOnlyCollection<string> roleNames)
    {
        ArgumentNullException.ThrowIfNull(roleNames);

        return AuthorizationServiceRoleExtensions.GetClosureIn(_snapshot, roleNames);
    }

    /// <summary>Gets the permissions of this policy, the same instance for every caller, see <see cref="PrincipalPermissions.Create"/>.</summary>
    internal PrincipalPermissions GetPermissions(AuthorizationService authorizationService)
    {
        var permissions = Volatile.Read(ref _permissions);
        if (permissions is not null)
        {
            return permissions;
        }

        var created = new PrincipalPermissions(authorizationService, this);
        return Interlocked.CompareExchange(ref _permissions, created, null) ?? created;
    }

    /// <summary>
    /// Drops the memos older than <paramref name="graphVersion"/> of the permissions of every principal of this policy's
    /// version of the roles, see <see cref="PrincipalCache.DropStaleMemos"/>.
    /// </summary>
    internal void DropStaleMemosOfSnapshot(long graphVersion) => _snapshot.Principals.DropStaleMemos(graphVersion);

    /// <summary>Drops the memos older than <paramref name="graphVersion"/> of the permissions, if they were created.</summary>
    internal void DropStaleMemos(long graphVersion) => Volatile.Read(ref _permissions)?.DropStaleMemos(graphVersion);
}
