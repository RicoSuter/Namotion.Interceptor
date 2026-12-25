using Namotion.Matter.Values;

namespace Namotion.Matter.Events;

/// <summary>An attribute value changed. A null value also means the attribute was removed.</summary>
/// <param name="NodeId">The node ID.</param>
/// <param name="Path">The attribute path.</param>
/// <param name="Value">The new value.</param>
public sealed record MatterAttributeUpdatedEvent(ulong NodeId, AttributePath Path, MatterValue Value) : MatterControllerEvent;
