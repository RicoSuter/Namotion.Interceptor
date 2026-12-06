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
    /// Renames a role in the roles of each principal, then writes and applies the configuration that holds it, as an edit
    /// dialog persists a subject, also when another failed. A principal holds the new name even when its configuration is
    /// not written.
    /// </summary>
    /// <param name="principals">The principals that name the role.</param>
    /// <param name="oldName">The name the principals hold.</param>
    /// <param name="newName">The name they hold afterwards.</param>
    /// <param name="rootManager">Writes the configurations; null writes none.</param>
    /// <returns>A line per principal whose configuration was not written, naming it; null when every one was written.</returns>
    public static async Task<List<string>?> RenameRoleAsync(
        IEnumerable<IPrincipal> principals, string oldName, string newName, RootManager? rootManager)
    {
        List<string>? errors = null;
        foreach (var principal in principals)
        {
            try
            {
                // A new array, as a subject notices only a replaced one.
                principal.Roles = [.. principal.Roles.Select(name => string.Equals(name, oldName, StringComparison.Ordinal) ? newName : name)];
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

    private static async Task<bool> WriteConfigurationAsync(IPrincipal principal, RootManager? rootManager)
    {
        if (rootManager is null || principal is not IInterceptorSubject subject || subject.TryGetConfigurationOwner() is not { } owner)
        {
            return false;
        }

        // Not canceled, so that a configuration is never left half written.
        var isWritten = await rootManager.GetConfigurationWriter(owner).WriteConfigurationAsync(owner, CancellationToken.None);
        if (owner is IConfigurable configurable)
        {
            await configurable.ApplyConfigurationAsync(CancellationToken.None);
        }

        return isWritten;
    }
}
