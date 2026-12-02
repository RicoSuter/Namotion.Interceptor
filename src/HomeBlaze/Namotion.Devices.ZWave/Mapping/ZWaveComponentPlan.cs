using System.Collections.Frozen;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave.Mapping;

/// <summary>
/// The components a complete node gets from its facts, each with the command class it comes from, and the command classes
/// per endpoint whose components come from reports because the endpoint has no supported report for them.
/// </summary>
internal sealed class ZWaveComponentPlan
{
    private readonly FrozenSet<(byte Endpoint, ZWaveCommandClassId CommandClass)> _reportDefined;

    public ZWaveComponentPlan(
        IReadOnlyDictionary<ZWaveComponentKey, ZWaveCommandClassId> components,
        IEnumerable<(byte Endpoint, ZWaveCommandClassId CommandClass)> reportDefined)
    {
        Components = components.ToFrozenDictionary();
        _reportDefined = reportDefined.ToFrozenSet();
    }

    /// <summary>Gets the planned components and the command class each comes from.</summary>
    public FrozenDictionary<ZWaveComponentKey, ZWaveCommandClassId> Components { get; }

    /// <summary>
    /// Gets whether a component of the key may come from a report of the command class: its command class is report-defined
    /// at the key's endpoint, or for a node-level component at any endpoint.
    /// </summary>
    public bool IsReportDefined(ZWaveComponentKey key, ZWaveCommandClassId commandClass)
    {
        if (!key.IsNodeLevel)
        {
            return _reportDefined.Contains((key.Endpoint, commandClass));
        }

        foreach (var (_, reportDefinedCommandClass) in _reportDefined)
        {
            if (reportDefinedCommandClass == commandClass)
            {
                return true;
            }
        }

        return false;
    }
}
