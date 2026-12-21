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

    /// <summary>
    /// The empty state of a Multi Channel endpoint that was set aside, recognized by its reference, see
    /// <see cref="CommandEncoding.GetAvailableState"/>. Every other state is another object.
    /// </summary>
    public static EndpointState SetAside { get; } = Empty with { };

    /// <summary>The reports of the endpoint's static interview, see <see cref="ZWaveEndpoint.CapabilityReports"/>.</summary>
    public ImmutableArray<IZWaveCommand> CapabilityReports { get; init; } = [];

    /// <summary>The generic device class of a Multi Channel endpoint from its Capability Report; 0 for the root and while not known.</summary>
    public byte GenericDeviceClass { get; init; }

    /// <summary>The specific device class of a Multi Channel endpoint from its Capability Report; 0 for the root and while not known.</summary>
    public byte SpecificDeviceClass { get; init; }

    /// <summary>
    /// The command classes the node reported version 0 for, which <see cref="WithCommandClassVersion"/> removed and
    /// <see cref="WithCommandClasses"/> does not add again.
    /// </summary>
    public FrozenSet<ZWaveCommandClassId> RemovedCommandClasses { get; init; } = FrozenSet<ZWaveCommandClassId>.Empty;

    /// <summary>Gets the first capability report of a type that <paramref name="predicate"/> accepts, or null.</summary>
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
    /// versions and interview states and every command class the list does not name. A command class of
    /// <see cref="RemovedCommandClasses"/> is not added.
    /// </summary>
    public EndpointState WithCommandClasses(ZWaveCommandClassList list)
    {
        var commandClasses = CommandClasses.ToDictionary();
        foreach (var id in list.Supported)
        {
            if (!RemovedCommandClasses.Contains(id))
            {
                commandClasses[id] = commandClasses.GetValueOrDefault(id) with { IsSupported = true };
            }
        }

        foreach (var id in list.Controlled)
        {
            if (!RemovedCommandClasses.Contains(id))
            {
                commandClasses[id] = commandClasses.GetValueOrDefault(id) with { IsControlled = true };
            }
        }

        return WithCommandClassStates(commandClasses);
    }

    /// <summary>Marks a command class as supported, in <paramref name="version"/> when its version is not known yet.</summary>
    public EndpointState WithSupportedCommandClass(ZWaveCommandClassId id, byte version)
    {
        var state = CommandClasses.GetValueOrDefault(id);
        return WithCommandClass(id, state with { IsSupported = true, Version = state.Version > 0 ? state.Version : version });
    }

    /// <summary>
    /// Applies the version the node reported for a command class of the endpoint. Version 0 removes the command class and
    /// adds it to <see cref="RemovedCommandClasses"/>, except Version and Manufacturer Specific, which every node must
    /// support and which become version 1. Basic in a
    /// version above 0 becomes supported, as no node information lists it. Any other command class keeps its flags, and
    /// one the endpoint does not list stays out.
    /// </summary>
    public EndpointState WithCommandClassVersion(ZWaveCommandClassId id, byte version)
    {
        var isListed = CommandClasses.TryGetValue(id, out var state);
        if (id == ZWaveCommandClassId.Basic && version > 0)
        {
            return WithCommandClass(id, state with { Version = version, IsSupported = true });
        }

        if (!isListed)
        {
            return this;
        }

        if (version > 0)
        {
            return WithCommandClass(id, state with { Version = version });
        }

        if (id is ZWaveCommandClassId.Version or ZWaveCommandClassId.ManufacturerSpecific)
        {
            return WithCommandClass(id, state with { Version = 1 });
        }

        var commandClasses = CommandClasses.ToDictionary();
        commandClasses.Remove(id);
        return (this with { RemovedCommandClasses = RemovedCommandClasses.Append(id).ToFrozenSet() }).WithCommandClassStates(commandClasses);
    }

    /// <summary>Sets every command class whose version is not known to version 1.</summary>
    public EndpointState WithUnknownVersionsAsOne() =>
        WithCommandClassStates(CommandClasses.Select(entry => entry.Value.Version == 0
            ? KeyValuePair.Create(entry.Key, entry.Value with { Version = 1 })
            : entry));

    /// <summary>Marks a listed command class as interviewed.</summary>
    public EndpointState WithInterviewed(ZWaveCommandClassId id) =>
        CommandClasses.TryGetValue(id, out var state) ? WithCommandClass(id, state with { IsInterviewed = true }) : this;

    /// <summary>
    /// Replaces the Wake Up Interval Report among the capability reports once the static part of Wake Up was interviewed,
    /// so that the interval and destination stay current after a report or a Set outside the interview; returns the same
    /// state before.
    /// </summary>
    public EndpointState WithWakeUpInterval(WakeUpIntervalReport report) =>
        CommandClasses.GetValueOrDefault(ZWaveCommandClassId.WakeUp).IsInterviewed
            ? this with { CapabilityReports = [.. CapabilityReports.Where(existing => existing is not WakeUpIntervalReport), report] }
            : this;

    /// <summary>Marks a listed command class as not interviewed, so that the interview asks for its static part again.</summary>
    public EndpointState WithoutInterviewed(ZWaveCommandClassId id) =>
        CommandClasses.TryGetValue(id, out var state) ? WithCommandClass(id, state with { IsInterviewed = false }) : this;

    /// <summary>Replaces the capability reports of a command class with <paramref name="reports"/> and marks it interviewed.</summary>
    public EndpointState WithCapabilityReports(ZWaveCommandClassId commandClass, ImmutableArray<IZWaveCommand> reports) =>
        (this with { CapabilityReports = [.. CapabilityReports.Where(report => report.CommandClass != commandClass), .. reports] })
            .WithInterviewed(commandClass);

    private EndpointState WithCommandClass(ZWaveCommandClassId id, CommandClassState state)
    {
        var commandClasses = CommandClasses.ToDictionary();
        commandClasses[id] = state;
        return WithCommandClassStates(commandClasses);
    }

    // Keeps every property beside the command classes, such as the capability reports and the device classes.
    private EndpointState WithCommandClassStates(IEnumerable<KeyValuePair<ZWaveCommandClassId, CommandClassState>> commandClasses)
    {
        var created = Create(commandClasses);
        return this with { CommandClasses = created.CommandClasses, Supported = created.Supported, Controlled = created.Controlled };
    }
}
