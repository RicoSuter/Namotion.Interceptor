namespace Namotion.Matter.Events;

/// <summary>A node was removed.</summary>
/// <param name="NodeId">The node ID.</param>
public sealed record MatterNodeRemovedEvent(ulong NodeId) : MatterControllerEvent;
