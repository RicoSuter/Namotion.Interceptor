using HomeBlaze.Authorization.Internal;
using Namotion.Interceptor.Authorization;

namespace HomeBlaze.Authorization;

/// <summary>
/// What one version of the roles knows about a principal holding a set of roles of a <see cref="PrincipalKind"/>, with or
/// without the administrator setting: its policy and whether it is a full administrator, both from the same version, see
/// <see cref="AuthorizationServiceRoleExtensions.GetPrincipal"/>. Its answers never change; it creates its
/// <see cref="PrincipalPermissions"/> when first asked and keeps them. Thread-safe.
/// </summary>
public sealed class PrincipalPolicy
{
    private readonly AuthorizationSnapshot _snapshot;

    private PrincipalPermissions? _permissions;

    internal PrincipalPolicy(
        AuthorizationSnapshot snapshot,
        AuthorizationResult result,
        PrincipalKind kind,
        bool isAdministrator)
    {
        _snapshot = snapshot;
        Policy = result.Policy;
        Error = result.Error;
        Kind = kind;
        IsAdministrator = isAdministrator;
    }

    /// <summary>
    /// The policy of the principal, or <see cref="AuthorizationPolicy.DenyAll"/> when <see cref="Error"/> is set. With
    /// <see cref="IsAdministrator"/>, every action on every member that neither the deny rules of the roles nor
    /// <see cref="SystemDenyRules.ForAdministrator"/> deny; otherwise what the roles allow and <see cref="SystemDenyRules.For"/>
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
    /// Whether the principal is a full administrator: it has <see cref="IsAdministrator"/> and its roles compile, so that a
    /// set naming an unknown or broken role, whose policy denies everything, never counts.
    /// </summary>
    public bool IsFullAdministrator => IsAdministrator && Error is null;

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
