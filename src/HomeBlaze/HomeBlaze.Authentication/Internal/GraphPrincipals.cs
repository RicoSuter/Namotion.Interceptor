using HomeBlaze.Abstractions;
using HomeBlaze.Authorization;
using HomeBlaze.Services;
using Namotion.Interceptor;

namespace HomeBlaze.Authentication.Internal;

/// <summary>Names the principals in the graph, see <see cref="IPrincipal"/>, and renames a role in them.</summary>
internal static class GraphPrincipals
{
    /// <summary>Gets the title of <paramref name="principal"/>, or the name of its type when it has none.</summary>
    public static string GetName(IPrincipal principal) =>
        principal is ITitleProvider { Title: { } title } ? title : principal.GetType().Name;

    /// <summary>
    /// Renames <paramref name="oldName"/> to <paramref name="newName"/> in the roles of each of <paramref name="principals"/>
    /// and applies the configuration that holds it, then writes each configuration through <paramref name="rootManager"/>
    /// (none when null), also when another failed. Every principal holds and applies the new name even when its
    /// configuration is not written.
    /// </summary>
    /// <returns>A line per principal whose configuration was not applied or written, naming it; null when every one was.</returns>
    public static async Task<List<string>?> RenameRoleAsync(
        IReadOnlyList<IPrincipal> principals, string oldName, string newName, RootManager? rootManager)
    {
        List<string>? errors = null;
        foreach (var principal in principals)
        {
            try
            {
                // A new array, as a subject notices only a replaced one.
                principal.Roles = [.. principal.Roles.Select(name => string.Equals(name, oldName, StringComparison.Ordinal) ? newName : name)];
                if (TryGetConfigurationOwner(principal) is IConfigurable configurable)
                {
                    await configurable.ApplyConfigurationAsync(CancellationToken.None);
                }
            }
            catch (Exception exception)
            {
                (errors ??= []).Add($"{GetName(principal)}: {exception.Message}");
            }
        }

        foreach (var principal in principals)
        {
            try
            {
                if (!await WriteConfigurationAsync(principal, rootManager))
                {
                    (errors ??= []).Add($"{GetName(principal)}: its configuration was not written.");
                }
            }
            catch (Exception exception)
            {
                (errors ??= []).Add($"{GetName(principal)}: {exception.Message}");
            }
        }

        return errors;
    }

    private static IInterceptorSubject? TryGetConfigurationOwner(IPrincipal principal) =>
        (principal as IInterceptorSubject)?.TryGetConfigurationOwner();

    private static async Task<bool> WriteConfigurationAsync(IPrincipal principal, RootManager? rootManager)
    {
        if (rootManager is null || TryGetConfigurationOwner(principal) is not { } owner)
        {
            return false;
        }

        // Not canceled, so that a configuration is never left half written.
        return await rootManager.GetConfigurationWriter(owner).WriteConfigurationAsync(owner, CancellationToken.None);
    }
}
