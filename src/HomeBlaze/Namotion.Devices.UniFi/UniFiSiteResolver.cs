using Namotion.Devices.UniFi.Client.Generated.Models;

namespace Namotion.Devices.UniFi;

/// <summary>
/// Finds the site a console reads.
/// </summary>
internal static class UniFiSiteResolver
{
    /// <summary>
    /// Finds the site that <paramref name="configuredSite"/> names by its internal reference or its name, ignoring
    /// case, or the only site when it is empty. Sites without an id are ignored.
    /// </summary>
    /// <param name="sites">The sites the console lists.</param>
    /// <param name="configuredSite">The configured <see cref="UniFiConsole.Site"/>.</param>
    /// <param name="siteId">The id of the site found, empty when none was.</param>
    /// <param name="error">Why no site was found, naming the sites; empty when one was.</param>
    internal static bool TryResolve(IReadOnlyList<SiteOverview> sites, string? configuredSite, out Guid siteId, out string error)
    {
        var candidates = new List<SiteOverview>(sites.Count);
        foreach (var site in sites)
        {
            if (site.Id is not null)
            {
                candidates.Add(site);
            }
        }

        var configured = configuredSite?.Trim();
        var matches = string.IsNullOrEmpty(configured)
            ? candidates
            : candidates.FindAll(candidate =>
                string.Equals(candidate.InternalReference, configured, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(candidate.Name, configured, StringComparison.OrdinalIgnoreCase));

        if (matches.Count == 1)
        {
            siteId = matches[0].Id!.Value;
            error = string.Empty;
            return true;
        }

        siteId = Guid.Empty;
        error = CreateError(candidates, configured, matches.Count);
        return false;
    }

    /// <returns>The name of the site, else its internal reference, else its id.</returns>
    internal static string GetName(SiteOverview site)
    {
        if (!string.IsNullOrEmpty(site.Name))
        {
            return site.Name;
        }

        return string.IsNullOrEmpty(site.InternalReference) ? site.Id?.ToString() ?? string.Empty : site.InternalReference;
    }

    private static string CreateError(List<SiteOverview> candidates, string? configured, int matchCount)
    {
        if (candidates.Count == 0)
        {
            return "The console lists no sites.";
        }

        var names = string.Join(", ", candidates.Select(GetName));
        if (string.IsNullOrEmpty(configured))
        {
            return $"The console has several sites. Set Site to one of: {names}";
        }

        return matchCount == 0
            ? $"Site '{configured}' not found. Sites: {names}"
            : $"Site '{configured}' matches several sites. Set Site to one of: {names}";
    }
}
