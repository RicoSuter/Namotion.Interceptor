using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Authorization.Internal;

/// <summary>
/// Finds the principals among the known subjects of a registry, see <see cref="IPrincipal"/>.
/// </summary>
internal static class PrincipalLookup
{
    /// <summary>Gets the principals among the known subjects.</summary>
    public static IReadOnlyList<IPrincipal> GetAll(ISubjectRegistry registry) =>
        [.. registry.KnownSubjects.Keys.OfType<IPrincipal>()];

    /// <summary>
    /// Gets the principals among the known subjects whose <see cref="IPrincipal.Roles"/> name <paramref name="roleName"/>,
    /// compared ordinally.
    /// </summary>
    public static IReadOnlyList<IPrincipal> GetNaming(ISubjectRegistry registry, string roleName)
    {
        List<IPrincipal>? principals = null;
        foreach (var subject in registry.KnownSubjects.Keys)
        {
            if (subject is IPrincipal principal && principal.Roles.Contains(roleName, StringComparer.Ordinal))
            {
                (principals ??= []).Add(principal);
            }
        }

        return principals ?? [];
    }
}
