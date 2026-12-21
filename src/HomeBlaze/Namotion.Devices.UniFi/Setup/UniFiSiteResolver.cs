using Namotion.Devices.UniFi.Client;
using Namotion.Devices.UniFi.Client.Generated.Models;

namespace Namotion.Devices.UniFi.Setup;

/// <summary>
/// Finds the site a console reads.
/// </summary>
internal static class UniFiSiteResolver
{
    /// <summary>
    /// Finds the site that <paramref name="configuredSite"/> names by its internal reference, else by its name, both
    /// ignoring case, else by its id, or the only site when it is empty. Sites without an id are ignored.
    /// </summary>
    /// <param name="sites">The sites the console lists.</param>
    /// <param name="configuredSite">The configured <see cref="UniFiConsole.Site"/>.</param>
    /// <param name="site">The site found, the default when none was.</param>
    /// <param name="error">Why no site was found, naming the sites; empty when one was.</param>
    internal static bool TryResolve(IReadOnlyList<SiteOverview> sites, string? configuredSite, out UniFiSite site, out string error)
    {
        var candidates = new List<SiteOverview>(sites.Count);
        foreach (var candidate in sites)
        {
            if (candidate.Id is not null)
            {
                candidates.Add(candidate);
            }
        }

        var configured = configuredSite?.Trim();
        var matches = string.IsNullOrEmpty(configured) ? candidates : FindMatches(candidates, configured);

        if (matches.Count == 1)
        {
            site = new UniFiSite(matches[0].Id!.Value, matches[0].InternalReference);
            error = string.Empty;
            return true;
        }

        site = default;
        error = CreateError(candidates, configured, matches.Count);
        return false;
    }

    /// <returns>The sites whose internal reference is <paramref name="configured"/>, else those with that name, else the one with that id.</returns>
    private static List<SiteOverview> FindMatches(List<SiteOverview> candidates, string configured)
    {
        var byInternalReference = candidates.FindAll(candidate =>
            string.Equals(candidate.InternalReference, configured, StringComparison.OrdinalIgnoreCase));
        if (byInternalReference.Count > 0)
        {
            return byInternalReference;
        }

        var byName = candidates.FindAll(candidate => string.Equals(candidate.Name, configured, StringComparison.OrdinalIgnoreCase));
        if (byName.Count > 0 || !Guid.TryParse(configured, out var id))
        {
            return byName;
        }

        return candidates.FindAll(candidate => candidate.Id == id);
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

    /// <returns>The site as a setup dialog offers it, with the value <see cref="TryResolve"/> finds it by; null for a
    /// site without an id, which <see cref="TryResolve"/> ignores.</returns>
    internal static UniFiSiteOption? CreateOption(SiteOverview site)
    {
        if (site.Id is not { } id)
        {
            return null;
        }

        if (!string.IsNullOrEmpty(site.InternalReference))
        {
            return new UniFiSiteOption(string.IsNullOrEmpty(site.Name) ? site.InternalReference : site.Name, site.InternalReference);
        }

        var value = id.ToString();
        return new UniFiSiteOption(string.IsNullOrEmpty(site.Name) ? value : site.Name, value);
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
