using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Network;

namespace Namotion.ZWave;

/// <summary>
/// The root device (index 0) or a Multi Channel endpoint of a node. The object stays the same while the node is in the
/// network; its command class sets are replaced, never changed.
/// </summary>
public sealed class ZWaveEndpoint
{
    private volatile EndpointState _state = EndpointState.Empty;

    internal ZWaveEndpoint(ZWaveNode node, byte index)
    {
        Node = node;
        Index = index;
    }

    public ZWaveNode Node { get; }

    /// <summary>The endpoint index: 0 for the root device, 1 to 127 for a Multi Channel endpoint.</summary>
    public byte Index { get; }

    /// <summary>
    /// The command classes the endpoint supports, with the version the node reported; 0 until the version was queried.
    /// </summary>
    public IReadOnlyDictionary<ZWaveCommandClassId, byte> SupportedCommandClasses => _state.Supported;

    /// <summary>The command classes the endpoint controls, with the version the node reported; 0 until queried.</summary>
    public IReadOnlyDictionary<ZWaveCommandClassId, byte> ControlledCommandClasses => _state.Controlled;

    /// <summary>Whether the endpoint supports the command class.</summary>
    public bool Supports(ZWaveCommandClassId commandClass) => _state.Supported.ContainsKey(commandClass);

    /// <summary>The current snapshot; replaced only on the dispatch loop.</summary>
    internal EndpointState State
    {
        get => _state;
        set => _state = value;
    }
}
