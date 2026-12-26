namespace Namotion.NuGet.Plugins.Resolution;

/// <summary>
/// Checks the version ranges that multiple plugins require of the same host-classified package.
/// </summary>
internal static class HostPackageVersionResolver
{
    /// <summary>
    /// Returns a conflict for each package whose ranges have no common subset.
    /// </summary>
    public static List<NuGetPluginRangeConflict> FindConflicts(
        Dictionary<string, List<(string PluginName, global::NuGet.Versioning.VersionRange Range)>> requirements)
    {
        var conflicts = new List<NuGetPluginRangeConflict>();

        foreach (var (packageName, pluginRanges) in requirements)
        {
            if (pluginRanges.Count == 0)
            {
                continue;
            }

            var combined = pluginRanges[0].Range;
            for (int i = 1; i < pluginRanges.Count; i++)
            {
                var common = global::NuGet.Versioning.VersionRange.CommonSubSet(
                    new[] { combined, pluginRanges[i].Range });

                if (common == null ||
                    common.Equals(global::NuGet.Versioning.VersionRange.None) ||
                    (common.HasLowerBound && common.HasUpperBound && common.MinVersion > common.MaxVersion))
                {
                    conflicts.Add(new NuGetPluginRangeConflict(
                        packageName,
                        pluginRanges
                            .Select(range => (range.PluginName, range.Range.ToNormalizedString()))
                            .ToList()));

                    break;
                }

                combined = common;
            }
        }

        return conflicts;
    }
}
