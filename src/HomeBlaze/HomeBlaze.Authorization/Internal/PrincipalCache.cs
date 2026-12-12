using System.Collections.Concurrent;
using System.Collections.Frozen;

namespace HomeBlaze.Authorization.Internal;

/// <summary>
/// The principals of one <see cref="AuthorizationSnapshot"/>, cached per distinct set of role names and kind, whose shared
/// permissions forget an older graph together, see <see cref="DropStaleMemos"/>. Thread-safe.
/// </summary>
internal sealed class PrincipalCache
{
    private readonly AuthorizationSnapshot _snapshot;
    private readonly ConcurrentDictionary<RoleNameSet, PrincipalPolicy>[] _principals = AuthorizationSnapshot.CreateCaches<PrincipalPolicy>();

    // The newest graph version DropStaleMemos ran for; compared and exchanged so that it runs once per version.
    private long _memosDroppedGraphVersion;

    public PrincipalCache(AuthorizationSnapshot snapshot) => _snapshot = snapshot;

    /// <summary>
    /// Gets the policy, role closure, roles with deny rules and whether the principal is a full administrator, all from
    /// the snapshot; cached per distinct set of names and kind, as policies are.
    /// </summary>
    public PrincipalPolicy Get(IReadOnlyCollection<string> roleNames, PrincipalKind kind)
    {
        var key = RoleNameSet.TryCreate(roleNames);
        if (key is null)
        {
            return Create(roleNames, kind);
        }

        var principals = _principals[(int)kind];
        if (principals.TryGetValue(key, out var cached))
        {
            return cached;
        }

        return principals.GetOrAdd(key, Create(key.Names, kind));
    }

    /// <summary>
    /// Drops the memos older than <paramref name="graphVersion"/> of the permissions of every cached principal, once per
    /// graph version, so that permissions nobody checks anymore do not hold the registrations of an older graph.
    /// </summary>
    public void DropStaleMemos(long graphVersion)
    {
        var dropped = Volatile.Read(ref _memosDroppedGraphVersion);
        while (dropped < graphVersion)
        {
            var current = Interlocked.CompareExchange(ref _memosDroppedGraphVersion, graphVersion, dropped);
            if (current == dropped)
            {
                foreach (var principals in _principals)
                {
                    // The enumerator, unlike Values, takes no lock.
                    foreach (var (_, principal) in principals)
                    {
                        principal.DropStaleMemos(graphVersion);
                    }
                }

                return;
            }

            dropped = current;
        }
    }

    private PrincipalPolicy Create(IReadOnlyCollection<string> roleNames, PrincipalKind kind)
    {
        var roleClosure = AuthorizationServiceRoleExtensions.GetClosureIn(_snapshot, roleNames);
        return new PrincipalPolicy(
            _snapshot,
            _snapshot.GetPolicy(roleNames, kind),
            kind,
            roleClosure.ToFrozenSet(StringComparer.Ordinal),
            AuthorizationServiceRoleExtensions.GetRolesWithDenyRulesIn(_snapshot, roleClosure),
            kind == PrincipalKind.Person && AuthorizationServiceRoleExtensions.IsFullAdministratorIn(_snapshot, roleNames, roleClosure));
    }
}
