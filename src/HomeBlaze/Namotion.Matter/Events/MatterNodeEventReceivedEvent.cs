using Namotion.Matter.Values;

namespace Namotion.Matter.Events;

/// <summary>A node reported a Matter event, such as a button press.</summary>
/// <param name="NodeId">The node ID.</param>
/// <param name="Path">The event path.</param>
/// <param name="EventNumber">The event number, increasing per node.</param>
/// <param name="Priority">The event priority: 0 debug, 1 info, 2 critical.</param>
/// <param name="Timestamp">The timestamp in milliseconds, on the clock <paramref name="TimestampType"/> names.</param>
/// <param name="TimestampType">The clock of <paramref name="Timestamp"/>.</param>
/// <param name="Data">The event payload, a struct keyed by field name, or null for an event without fields.</param>
public sealed record MatterNodeEventReceivedEvent(
    ulong NodeId,
    EventPath Path,
    ulong EventNumber,
    byte Priority,
    long Timestamp,
    MatterEventTimestampType TimestampType,
    MatterValue Data) : MatterControllerEvent;
