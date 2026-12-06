using HomeBlaze.Authorization;

namespace HomeBlaze.Automation;

/// <summary>
/// The permissions of an automation with the roles asked for last, see <see cref="AutomationTargets.GetPermissions(Automation, IReadOnlyList{string})"/>:
/// the same instance, with what it remembers, while the roles and the authorization snapshot stay the same. Thread-safe.
/// </summary>
public sealed class AutomationPermissionsCache
{
    private readonly AuthorizationService _authorizationService;

    // The permissions asked for last with the principal they belong to; read and written with Volatile.
    private CachedPermissions? _last;

    /// <summary>Creates the cache of the permissions of the automation, compiled by its authorization service.</summary>
    public AutomationPermissionsCache(Automation automation)
        : this(automation.AuthorizationService)
    {
    }

    internal AutomationPermissionsCache(AuthorizationService authorizationService)
    {
        _authorizationService = authorizationService;
    }

    /// <summary>Gets the permissions of the automation with the roles now.</summary>
    public PrincipalPermissions Get(IReadOnlyCollection<string> roles)
    {
        // The principal is the same instance while the roles and the authorization snapshot stay the same, and so are the
        // permissions; created from the roles after the principal was read, they are never older than it.
        var principal = _authorizationService.GetPrincipal(roles, PrincipalKind.NonHuman);
        var last = Volatile.Read(ref _last);
        if (last is null || !ReferenceEquals(last.Principal, principal))
        {
            last = new CachedPermissions(principal, AutomationTargets.GetPermissions(_authorizationService, roles));
            Volatile.Write(ref _last, last);
        }

        return last.Permissions;
    }

    private sealed record CachedPermissions(PrincipalPolicy Principal, PrincipalPermissions Permissions);
}
