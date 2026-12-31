namespace Namotion.Matter.Events;

/// <summary>A node's structure (such as an added or removed endpoint), availability or set of attributes changed; the node replaces the previous one.</summary>
/// <param name="Node">The node.</param>
public sealed record MatterNodeUpdatedEvent(MatterNode Node) : MatterControllerEvent;
