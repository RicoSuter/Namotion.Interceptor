namespace Namotion.Matter.Events;

/// <summary>A node was commissioned or imported.</summary>
/// <param name="Node">The node.</param>
public sealed record MatterNodeAddedEvent(MatterNode Node) : MatterControllerEvent;
