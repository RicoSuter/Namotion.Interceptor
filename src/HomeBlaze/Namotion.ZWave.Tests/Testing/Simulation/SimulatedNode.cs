using System.Collections.Concurrent;
using System.Collections.Immutable;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Tests.Testing.Simulation;

/// <summary>
/// A scripted node of the simulated controller: its protocol info, node information, reachability and the answers to
/// the commands it receives, per endpoint. Thread-safe.
/// </summary>
internal sealed class SimulatedNode
{
    private readonly Lock _lock = new();
    private readonly Dictionary<(byte Endpoint, ZWaveCommandClassId CommandClass, byte Command), Func<IZWaveCommand, IZWaveCommand?>> _answers = [];
    private readonly List<(byte Endpoint, IZWaveCommand Command)> _received = [];
    private bool _isDead;
    private bool _isAwake;
    private int _missedAcknowledgements;
    private int _jammedTransmissions;
    private int _droppedAnswers;

    public SimulatedNode(byte nodeId, byte[] protocolInfo, params ZWaveCommandClassId[] commandClasses)
    {
        NodeId = nodeId;
        ProtocolInfo = protocolInfo;
        CommandClasses = [.. commandClasses];
    }

    public byte NodeId { get; }

    /// <summary>The GetNodeProtocolInfo response of the node.</summary>
    public byte[] ProtocolInfo { get; }

    public ImmutableArray<ZWaveCommandClassId> CommandClasses { get; }

    public bool IsListening => (ProtocolInfo[0] & 0x80) != 0;

    /// <summary>Whether the node never acknowledges, like a node without power.</summary>
    public bool IsDead
    {
        get { lock (_lock) { return _isDead; } }
        set { lock (_lock) { _isDead = value; } }
    }

    /// <summary>Whether a sleeping node is awake; it falls asleep again on Wake Up No More Information.</summary>
    public bool IsAwake
    {
        get { lock (_lock) { return _isAwake; } }
        set { lock (_lock) { _isAwake = value; } }
    }

    /// <summary>The number of following transmissions the node does not acknowledge although it is reachable.</summary>
    public int MissedAcknowledgements
    {
        get { lock (_lock) { return _missedAcknowledgements; } }
        set { lock (_lock) { _missedAcknowledgements = value; } }
    }

    /// <summary>
    /// The number of following transmissions the controller reports as failed (status Fail), as when the radio channel is
    /// jammed; the node does not receive them.
    /// </summary>
    public int JammedTransmissions
    {
        get { lock (_lock) { return _jammedTransmissions; } }
        set { lock (_lock) { _jammedTransmissions = value; } }
    }

    /// <summary>The number of following answers the node does not send, so the host's report wait times out.</summary>
    public int DroppedAnswers
    {
        get { lock (_lock) { return _droppedAnswers; } }
        set { lock (_lock) { _droppedAnswers = value; } }
    }

    /// <summary>The number of following answers the node does not send, per request type.</summary>
    public ConcurrentDictionary<Type, int> DroppedAnswersOf { get; } = new();

    public bool IsReachable
    {
        get
        {
            lock (_lock)
            {
                return IsReachableUnderLock;
            }
        }
    }

    /// <summary>The node information after the update type and node ID: length, basic, generic, specific, command classes.</summary>
    public byte[] NodeInformation =>
    [
        (byte)(3 + CommandClasses.Length),
        ProtocolInfo[3],
        ProtocolInfo[4],
        ProtocolInfo.Length > 5 ? ProtocolInfo[5] : (byte)0,
        .. CommandClasses.Select(id => (byte)id)
    ];

    /// <summary>The commands the node acknowledged, in order, with the endpoint they were addressed to.</summary>
    public IReadOnlyList<(byte Endpoint, IZWaveCommand Command)> Received
    {
        get
        {
            lock (_lock)
            {
                return _received.ToArray();
            }
        }
    }

    private bool IsReachableUnderLock => !_isDead && (IsListening || _isAwake);

    /// <summary>
    /// Answers a command of the given endpoint; the answer may be null for a command that gets none. The answer runs
    /// under the node's lock and the simulated stick's lock, so it must not call into either.
    /// </summary>
    public SimulatedNode On<TRequest>(Func<TRequest, IZWaveCommand?> answer, byte endpoint = 0)
        where TRequest : class, IZWaveCommand<TRequest>
    {
        lock (_lock)
        {
            _answers[(endpoint, TRequest.CommandClassId, TRequest.CommandId)] = command => answer((TRequest)command);
        }

        return this;
    }

    /// <summary>Receives a command; returns the transmit status and adds the answer, if any, to <paramref name="answers"/>.</summary>
    internal ZWaveTransmitStatus Receive(byte endpoint, IZWaveCommand command, List<(byte Endpoint, IZWaveCommand Command)> answers)
    {
        lock (_lock)
        {
            if (_jammedTransmissions > 0)
            {
                _jammedTransmissions--;
                return ZWaveTransmitStatus.Fail;
            }

            if (!IsReachableUnderLock)
            {
                return ZWaveTransmitStatus.NoAck;
            }

            if (_missedAcknowledgements > 0)
            {
                _missedAcknowledgements--;
                return ZWaveTransmitStatus.NoAck;
            }

            _received.Add((endpoint, command));
            if (command is WakeUpNoMoreInformation)
            {
                _isAwake = false;
            }

            if (_answers.TryGetValue((endpoint, command.CommandClass, command.Command), out var answer) && answer(command) is { } reply)
            {
                if (_droppedAnswers > 0)
                {
                    _droppedAnswers--;
                }
                else if (DroppedAnswersOf.TryGetValue(command.GetType(), out var dropped) && dropped > 0)
                {
                    DroppedAnswersOf[command.GetType()] = dropped - 1;
                }
                else
                {
                    answers.Add((endpoint, reply));
                }
            }

            return ZWaveTransmitStatus.Ok;
        }
    }
}
