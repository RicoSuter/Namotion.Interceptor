using System.Collections.Immutable;
using Namotion.ZWave;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave.Mapping;

/// <summary>
/// What the library reads from an endpoint: its device classes, its supported command classes with their versions (0
/// while not queried) and the capability reports of the interview. Immutable, so that planning and routing are pure.
/// </summary>
internal sealed record ZWaveEndpointFacts(
    byte Index,
    byte GenericDeviceClass,
    byte SpecificDeviceClass,
    IReadOnlyDictionary<ZWaveCommandClassId, byte> CommandClasses,
    ImmutableArray<IZWaveCommand> CapabilityReports)
{
    /// <summary>Gets whether the endpoint supports the command class.</summary>
    public bool Supports(ZWaveCommandClassId commandClass) => CommandClasses.ContainsKey(commandClass);

    /// <summary>Gets the first capability report of a type that the predicate accepts, or null.</summary>
    public TReport? GetCapabilityReport<TReport>(Func<TReport, bool>? predicate = null)
        where TReport : class, IZWaveCommand
    {
        foreach (var report in CapabilityReports)
        {
            if (report is TReport typed && (predicate is null || predicate(typed)))
            {
                return typed;
            }
        }

        return null;
    }

    /// <summary>Copies the facts of an SDK endpoint; its collections are immutable snapshots, so they are not copied.</summary>
    public static ZWaveEndpointFacts From(ZWaveEndpoint endpoint) => new(
        endpoint.Index,
        endpoint.GenericDeviceClass,
        endpoint.SpecificDeviceClass,
        endpoint.SupportedCommandClasses,
        endpoint.CapabilityReports);
}
