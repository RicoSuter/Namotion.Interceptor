using System.Collections.Frozen;
using System.Collections.Immutable;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Network;

/// <summary>The version and interview state of a command class on an endpoint. Version 0 means not queried yet.</summary>
internal readonly record struct CommandClassState(byte Version, bool IsSupported, bool IsControlled, bool IsInterviewed);

/// <summary>An immutable snapshot of an endpoint.</summary>
internal sealed record EndpointState(
    FrozenDictionary<ZWaveCommandClassId, CommandClassState> CommandClasses,
    FrozenDictionary<ZWaveCommandClassId, byte> Supported,
    FrozenDictionary<ZWaveCommandClassId, byte> Controlled)
{
    public static EndpointState Empty { get; } = Create(FrozenDictionary<ZWaveCommandClassId, CommandClassState>.Empty);

    /// <summary>The reports of the endpoint's static interview, see <see cref="ZWaveEndpoint.CapabilityReports"/>.</summary>
    public ImmutableArray<IZWaveCommand> CapabilityReports { get; init; } = [];

    public static EndpointState Create(IEnumerable<KeyValuePair<ZWaveCommandClassId, CommandClassState>> commandClasses)
    {
        var all = commandClasses.ToFrozenDictionary();
        return new EndpointState(
            all,
            all.Where(entry => entry.Value.IsSupported).ToFrozenDictionary(entry => entry.Key, entry => entry.Value.Version),
            all.Where(entry => entry.Value.IsControlled).ToFrozenDictionary(entry => entry.Key, entry => entry.Value.Version));
    }

    /// <summary>
    /// Adds the supported and controlled command classes of a list, such as a node information frame, keeping the known
    /// versions and interview states and every command class the list does not name.
    /// </summary>
    public EndpointState WithCommandClasses(ZWaveCommandClassList list)
    {
        var commandClasses = CommandClasses.ToDictionary();
        foreach (var id in list.Supported)
        {
            commandClasses[id] = commandClasses.GetValueOrDefault(id) with { IsSupported = true };
        }

        foreach (var id in list.Controlled)
        {
            commandClasses[id] = commandClasses.GetValueOrDefault(id) with { IsControlled = true };
        }

        return WithCommandClassStates(commandClasses);
    }

    /// <summary>Marks a command class as supported, in <paramref name="version"/> when its version is not known yet.</summary>
    public EndpointState WithSupportedCommandClass(ZWaveCommandClassId id, byte version)
    {
        var commandClasses = CommandClasses.ToDictionary();
        var state = commandClasses.GetValueOrDefault(id);
        commandClasses[id] = state with { IsSupported = true, Version = state.Version > 0 ? state.Version : version };
        return WithCommandClassStates(commandClasses);
    }

    private EndpointState WithCommandClassStates(IEnumerable<KeyValuePair<ZWaveCommandClassId, CommandClassState>> commandClasses) =>
        Create(commandClasses) with { CapabilityReports = CapabilityReports };
}
