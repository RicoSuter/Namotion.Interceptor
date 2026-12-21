using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave.Mapping;

/// <summary>Decides which endpoint's components a report updates.</summary>
internal static class ZWaveEndpointRouting
{
    /// <summary>
    /// Gets the endpoint whose components a report of the command class updates: the reporting endpoint, except that a root
    /// report of a command class that Multi Channel endpoints have goes to the single endpoint with it; null when several
    /// endpoints have it, so the report is ignored.
    /// </summary>
    public static byte? Resolve(ZWaveNodeFacts node, byte endpoint, ZWaveCommandClassId commandClass)
    {
        if (endpoint != 0 || !node.HasEndpoints)
        {
            return endpoint;
        }

        byte? single = null;
        foreach (var candidate in node.Endpoints)
        {
            if (candidate.Index == 0 || !candidate.Supports(commandClass))
            {
                continue;
            }

            if (single is not null)
            {
                return null;
            }

            single = candidate.Index;
        }

        return single ?? 0;
    }
}
