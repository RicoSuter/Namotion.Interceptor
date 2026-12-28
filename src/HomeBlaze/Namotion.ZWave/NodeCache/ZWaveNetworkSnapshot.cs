using System.Collections.Immutable;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.NodeCache;

/// <summary>
/// The static facts of a network: per node the interview stage, the protocol info and the endpoints with their command
/// classes, versions and capability reports. Holds no readings.
/// </summary>
public sealed record ZWaveNetworkSnapshot(int FormatVersion, ImmutableArray<ZWaveNodeSnapshot> Nodes)
{
    /// <summary>The format version this library writes and reads.</summary>
    public const int CurrentFormatVersion = 1;
}

/// <summary>
/// A node of a <see cref="ZWaveNetworkSnapshot"/>. <see cref="ProtocolInfo"/> is the protocol info as the controller
/// reported it, which the next connect compares with the controller's answer; the device classes the node reported itself
/// are those of the root endpoint.
/// </summary>
public sealed record ZWaveNodeSnapshot(byte NodeId, ZWaveInterviewStage InterviewStage, ZWaveProtocolInfo ProtocolInfo, ImmutableArray<ZWaveEndpointSnapshot> Endpoints);

/// <summary>
/// An endpoint of a <see cref="ZWaveNodeSnapshot"/>. The device classes of the root are those of the node, from its node
/// information frame once the interview read it; a Multi Channel endpoint has no basic device class (0). The capability
/// reports are encoded commands in hexadecimal; the removed command classes are those the node reported version 0 for,
/// which a node information frame does not add again.
/// </summary>
public sealed record ZWaveEndpointSnapshot(
    byte Index,
    byte BasicDeviceClass,
    byte GenericDeviceClass,
    byte SpecificDeviceClass,
    ImmutableArray<ZWaveCommandClassSnapshot> CommandClasses,
    ImmutableArray<string> CapabilityReports,
    ImmutableArray<ZWaveCommandClassId> RemovedCommandClasses);

/// <summary>
/// A command class of an endpoint, with its version (0 when not queried), whether its static part is interviewed and the
/// revision of the library's interview of the command class it was interviewed in (0 when not interviewed). A command
/// class whose interview revision differs from the library's is interviewed again.
/// </summary>
public sealed record ZWaveCommandClassSnapshot(ZWaveCommandClassId Id, byte Version, bool IsSupported, bool IsControlled, bool IsInterviewed, int InterviewRevision);
