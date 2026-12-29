using System.Collections.Immutable;

namespace Namotion.ZWave.CommandClasses;

/// <summary>
/// Unwraps the CRC-16, Multi Channel (and its version 1 Multi Instance), Multi Command and Supervision encapsulations,
/// and wraps a command for an endpoint.
/// </summary>
public static class ZWaveEncapsulation
{
    private const byte MaximumEndpoint = 127;

    private readonly record struct Context(byte Endpoint, ZWaveEncapsulationLayers Flags, ZWaveSupervisionSession? Supervision);

    /// <summary>
    /// Decodes a received command and the commands it encapsulates, in order. Never throws and never returns an empty
    /// list: an invalid encapsulation (such as a wrong checksum, a second layer of the same kind or a Multi Instance
    /// instance above 127), or one that carries no command, becomes one <see cref="UnknownCommand"/> with
    /// <see cref="UnknownCommandReason.Malformed"/>, and Security, Security 2 and Transport Service commands one with
    /// <see cref="UnknownCommandReason.Unsupported"/>.
    /// </summary>
    public static ImmutableArray<ZWaveReceivedCommand> Decode(ReadOnlySpan<byte> command)
    {
        var results = ImmutableArray.CreateBuilder<ZWaveReceivedCommand>(1);
        Decode(command, new Context(0, ZWaveEncapsulationLayers.None, null), results);
        return results.DrainToImmutable();
    }

    /// <summary>
    /// Encodes a command for an endpoint: as is for the root device (0), otherwise wrapped in the Multi Channel
    /// encapsulation for a node with Multi Channel version 2 or later, or in the Multi Instance encapsulation for version 1.
    /// </summary>
    /// <param name="command">The command to encode.</param>
    /// <param name="version">The version of the command's command class on the node.</param>
    /// <param name="endpoint">The endpoint, 0 for the root device.</param>
    /// <param name="multiChannelVersion">The version of the Multi Channel command class on the node, ignored for the root device.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="endpoint"/> is above 127 or, for an endpoint above 0, <paramref name="multiChannelVersion"/> is 0; or see <see cref="IZWaveCommand.EncodePayload"/>.</exception>
    /// <exception cref="InvalidOperationException">See <see cref="IZWaveCommand.EncodePayload"/>.</exception>
    public static byte[] Encode(IZWaveCommand command, byte version, byte endpoint, byte multiChannelVersion)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(endpoint, MaximumEndpoint);
        if (endpoint == 0)
        {
            return command.Encode(version);
        }

        ArgumentOutOfRangeException.ThrowIfZero(multiChannelVersion);
        var inner = command.Encode(version);
        if (multiChannelVersion < MultiChannelCmdEncap.MinimumVersion)
        {
            return new MultiChannelMultiInstanceCmdEncap
            {
                Instance = endpoint,
                EncapsulatedCommandClass = (ZWaveCommandClassId)inner[0],
                EncapsulatedCommand = inner[1],
                Parameter = inner.AsMemory(2)
            }.Encode(MultiChannelMultiInstanceCmdEncap.MinimumVersion);
        }

        return new MultiChannelCmdEncap
        {
            SourceEndPoint = 0,
            DestinationEndPoint = endpoint,
            BitAddress = false,
            EncapsulatedCommandClass = (ZWaveCommandClassId)inner[0],
            EncapsulatedCommand = inner[1],
            Parameter = inner.AsMemory(2)
        }.Encode(MultiChannelCmdEncap.MinimumVersion);
    }

    /// <summary>
    /// Creates the answers to the supervised commands of one received frame, as <see cref="Decode(ReadOnlySpan{byte})"/>
    /// returned them: one Supervision Report per session, keyed by the endpoint and session ID of its Supervision Get, in
    /// the order of the sessions' first commands. The status is No Support when a command of the session is an
    /// <see cref="UnknownCommand"/> with <see cref="UnknownCommandReason.Unknown"/> or <see cref="UnknownCommandReason.Unsupported"/>,
    /// otherwise Fail when one is <see cref="UnknownCommandReason.Malformed"/>, otherwise Success. The caller sends each
    /// report to the endpoint of its answer, in the encapsulations that were outside the Supervision Get. Commands
    /// received without Supervision get no answer.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="received"/> is a default array.</exception>
    public static ImmutableArray<ZWaveSupervisionAnswer> CreateSupervisionAnswers(ImmutableArray<ZWaveReceivedCommand> received)
    {
        if (received.IsDefault)
        {
            throw new ArgumentException("The received commands must not be a default array.", nameof(received));
        }

        var sessions = new List<(ZWaveSupervisionSession Session, SupervisionStatus Status)>();
        foreach (var command in received)
        {
            if (command.Supervision is not { } session)
            {
                continue;
            }

            var status = GetStatus(command.Command);
            var index = IndexOf(sessions, session);
            if (index < 0)
            {
                sessions.Add((session, status));
            }
            else if (Rank(status) > Rank(sessions[index].Status))
            {
                sessions[index] = (sessions[index].Session, status);
            }
        }

        var answers = ImmutableArray.CreateBuilder<ZWaveSupervisionAnswer>(sessions.Count);
        foreach (var (session, status) in sessions)
        {
            answers.Add(new ZWaveSupervisionAnswer(session.Endpoint, session.LayersOutsideSupervision, new SupervisionReport
            {
                SessionId = session.SessionId,
                WakeUpRequest = false,
                MoreStatusUpdates = false,
                Status = status,
                Duration = 0
            }));
        }

        return answers.MoveToImmutable();
    }

    private static SupervisionStatus GetStatus(IZWaveCommand command) => command switch
    {
        UnknownCommand { Reason: UnknownCommandReason.Malformed } => SupervisionStatus.Fail,
        UnknownCommand => SupervisionStatus.NoSupport,
        _ => SupervisionStatus.Success
    };

    private static int Rank(SupervisionStatus status) => status switch
    {
        SupervisionStatus.NoSupport => 2,
        SupervisionStatus.Fail => 1,
        _ => 0
    };

    private static int IndexOf(List<(ZWaveSupervisionSession Session, SupervisionStatus Status)> sessions, ZWaveSupervisionSession session)
    {
        for (var index = 0; index < sessions.Count; index++)
        {
            if (sessions[index].Session.Endpoint == session.Endpoint && sessions[index].Session.SessionId == session.SessionId)
            {
                return index;
            }
        }

        return -1;
    }

    // A whole command: the command class ID, the command ID and the payload.
    private static void Decode(ReadOnlySpan<byte> command, Context context, ImmutableArray<ZWaveReceivedCommand>.Builder results)
    {
        if (command.Length < 2)
        {
            Add(results, UnknownCommand.Create(command, UnknownCommandReason.Malformed), context);
            return;
        }

        Decode(command[0], command[1], command[2..], context, results);
    }

    private static void Decode(byte commandClass, byte command, ReadOnlySpan<byte> payload, Context context, ImmutableArray<ZWaveReceivedCommand>.Builder results)
    {
        if (IsUnsupported(commandClass))
        {
            Add(results, Unknown(commandClass, command, payload, UnknownCommandReason.Unsupported), context);
            return;
        }

        switch (ZWaveCommandDecoder.Decode(commandClass, command, payload))
        {
            case Crc16Encap crc16 when !context.Flags.HasFlag(ZWaveEncapsulationLayers.Crc16):
                if (Crc16.Compute(commandClass, command, payload[..^2]) != crc16.Checksum)
                {
                    Add(results, Unknown(commandClass, command, payload, UnknownCommandReason.Malformed), context);
                    return;
                }

                Decode((byte)crc16.EncapsulatedCommandClass, crc16.EncapsulatedCommand, crc16.Data.Span, context with { Flags = context.Flags | ZWaveEncapsulationLayers.Crc16 }, results);
                return;
            case MultiChannelCmdEncap multiChannel when !context.Flags.HasFlag(ZWaveEncapsulationLayers.MultiChannel):
                Decode((byte)multiChannel.EncapsulatedCommandClass, multiChannel.EncapsulatedCommand, multiChannel.Parameter.Span,
                    context with { Endpoint = multiChannel.SourceEndPoint, Flags = context.Flags | ZWaveEncapsulationLayers.MultiChannel }, results);
                return;
            case MultiChannelMultiInstanceCmdEncap when payload[0] > MaximumEndpoint:
                // Version 1 defines the instance as a whole byte, which the decoded record and an endpoint cannot hold.
                Add(results, Unknown(commandClass, command, payload, UnknownCommandReason.Malformed), context);
                return;
            case MultiChannelMultiInstanceCmdEncap multiInstance when !context.Flags.HasFlag(ZWaveEncapsulationLayers.MultiChannel):
                Decode((byte)multiInstance.EncapsulatedCommandClass, multiInstance.EncapsulatedCommand, multiInstance.Parameter.Span,
                    context with { Endpoint = multiInstance.Instance, Flags = context.Flags | ZWaveEncapsulationLayers.MultiChannel | ZWaveEncapsulationLayers.MultiInstance }, results);
                return;
            case MultiCmdEncap { EncapsulatedCommands.IsEmpty: true }:
                // Every encapsulation yields a command, so a Supervision session is always answered.
                Add(results, Unknown(commandClass, command, payload, UnknownCommandReason.Malformed), context);
                return;
            case MultiCmdEncap multiCommand when !context.Flags.HasFlag(ZWaveEncapsulationLayers.MultiCommand):
                foreach (var entry in multiCommand.EncapsulatedCommands)
                {
                    Decode((byte)entry.EncapsulatedCommandClass, entry.EncapsulatedCommand, entry.Data.Span, context with { Flags = context.Flags | ZWaveEncapsulationLayers.MultiCommand }, results);
                }

                return;
            case SupervisionGet supervision when !context.Flags.HasFlag(ZWaveEncapsulationLayers.Supervision):
                Decode(supervision.EncapsulatedCommandBytes.Span, context with
                {
                    Flags = context.Flags | ZWaveEncapsulationLayers.Supervision,
                    Supervision = new ZWaveSupervisionSession(supervision.SessionId, context.Endpoint, context.Flags)
                }, results);
                return;
            case Crc16Encap or MultiChannelCmdEncap:
            case MultiChannelMultiInstanceCmdEncap or MultiCmdEncap or SupervisionGet:
                Add(results, Unknown(commandClass, command, payload, UnknownCommandReason.Malformed), context);
                return;
            case var decoded:
                Add(results, decoded, context);
                return;
        }
    }

    private static void Add(ImmutableArray<ZWaveReceivedCommand>.Builder results, IZWaveCommand command, Context context)
        => results.Add(new ZWaveReceivedCommand(command, context.Endpoint, context.Flags, context.Supervision));

    private static UnknownCommand Unknown(byte commandClass, byte command, ReadOnlySpan<byte> payload, UnknownCommandReason reason)
        => new((ZWaveCommandClassId)commandClass, command, payload.ToArray(), reason);

    private static bool IsUnsupported(byte commandClass)
        => commandClass is (byte)ZWaveCommandClassId.Security or (byte)ZWaveCommandClassId.Security2 or (byte)ZWaveCommandClassId.TransportService;
}
