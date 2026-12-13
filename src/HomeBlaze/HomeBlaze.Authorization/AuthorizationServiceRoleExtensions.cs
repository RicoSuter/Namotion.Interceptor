using System.Collections.Frozen;
using HomeBlaze.Authorization.Internal;
using Namotion.Interceptor.Authorization;

namespace HomeBlaze.Authorization;

/// <summary>
/// Answers questions about the role names of principals and changes of the custom roles with <see cref="AuthorizationService"/>.
/// </summary>
public static class AuthorizationServiceRoleExtensions
{
    /// <summary>
    /// Gets what one snapshot of the roles knows about a principal holding <paramref name="roles"/> of
    /// <paramref name="kind"/>, with the administrator setting when <paramref name="isAdministrator"/> is true, see
    /// <see cref="PrincipalPolicy"/>. Results are cached as those of
    /// <see cref="AuthorizationService.GetPolicy(IReadOnlyCollection{string}, PrincipalKind)"/> are.
    /// </summary>
    /// <param name="service">The authorization service.</param>
    /// <param name="roles">The role names of the principal.</param>
    /// <param name="kind">The kind of the principal.</param>
    /// <param name="isAdministrator">
    /// Whether the principal is a signed-in person with the administrator setting, as the user store holds it now; never
    /// read from a claim of a session.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="isAdministrator"/> is true for a kind other than <see cref="PrincipalKind.Person"/>.</exception>
    public static PrincipalPolicy GetPrincipal(this AuthorizationService service, IReadOnlyCollection<string> roles, PrincipalKind kind, bool isAdministrator)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(roles);
        if (isAdministrator && kind != PrincipalKind.Person)
        {
            throw new ArgumentException($"Only a {nameof(PrincipalKind.Person)} can be an administrator, not a principal of the kind {kind}.", nameof(isAdministrator));
        }

        return service.GetSnapshot().Principals.Get(roles, kind, isAdministrator);
    }

    internal static HashSet<string> GetClosureIn(AuthorizationSnapshot snapshot, IReadOnlyCollection<string> roleNames)
    {
        var closure = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>(roleNames);
        while (pending.TryPop(out var name))
        {
            if (string.IsNullOrWhiteSpace(name) || !closure.Add(name))
            {
                continue;
            }

            if (snapshot.TryGetIncludes(name) is { } includes)
            {
                foreach (var include in includes)
                {
                    pending.Push(include);
                }
            }
        }

        return closure;
    }

    internal static FrozenSet<string> GetRolesWithDenyRulesIn(AuthorizationSnapshot snapshot, IReadOnlySet<string> roleClosure)
    {
        HashSet<string>? rolesWithDenyRules = null;
        foreach (var name in roleClosure)
        {
            if (snapshot.HasDenyRules(name) is not false)
            {
                (rolesWithDenyRules ??= new HashSet<string>(StringComparer.Ordinal)).Add(name);
            }
        }

        return rolesWithDenyRules?.ToFrozenSet(StringComparer.Ordinal) ?? FrozenSet<string>.Empty;
    }

    /// <summary>
    /// Gets why the custom role named <paramref name="name"/> could not be used when <paramref name="customRoles"/> were the
    /// complete set of custom roles, or null: the role or a role it includes does not compile or does not exist. No other
    /// role matters, so that a broken role does not block changes of the others.
    /// </summary>
    public static string? GetRoleError(this AuthorizationService service, string name, IReadOnlyList<AuthorizationRole> customRoles)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(customRoles);

        return AuthorizationSnapshot.BuildCandidate(customRoles, service.PathProvider).GetPolicy([name], PrincipalKind.NonHuman).Error;
    }

    /// <summary>
    /// Gets why replacing the custom roles <paramref name="currentRoles"/> by <paramref name="candidateRoles"/>, each the
    /// complete set of custom roles, would break a principal, or null. A principal breaks when its roles compile now,
    /// with the system rules of a person, and would not compile, or would name a role that does not exist, with the
    /// candidate; one whose roles fail now never blocks a change, so a change can repair it.
    /// </summary>
    /// <returns>The principals that would break and the reason for the first of them, or null.</returns>
    public static string? ValidateRoles(
        this AuthorizationService service,
        IReadOnlyList<AuthorizationRole> currentRoles,
        IReadOnlyList<AuthorizationRole> candidateRoles,
        IEnumerable<PrincipalRoleSet> principalRoleSets)
    {
        ArgumentNullException.ThrowIfNull(service);

        return RoleChangeValidation.Validate(currentRoles, candidateRoles, principalRoleSets, rename: null, service.PathProvider);
    }

    /// <summary>
    /// As <see cref="ValidateRoles(AuthorizationService, IReadOnlyList{AuthorizationRole}, IReadOnlyList{AuthorizationRole}, IEnumerable{PrincipalRoleSet})"/>,
    /// for a change that renames the role <paramref name="oldName"/> to <paramref name="newName"/> in every principal,
    /// so that the role sets are compiled with the new name against the candidate.
    /// </summary>
    public static string? ValidateRoles(
        this AuthorizationService service,
        IReadOnlyList<AuthorizationRole> currentRoles,
        IReadOnlyList<AuthorizationRole> candidateRoles,
        IEnumerable<PrincipalRoleSet> principalRoleSets,
        string oldName,
        string newName)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(oldName);
        ArgumentNullException.ThrowIfNull(newName);

        return RoleChangeValidation.Validate(currentRoles, candidateRoles, principalRoleSets, (oldName, newName), service.PathProvider);
    }
}
