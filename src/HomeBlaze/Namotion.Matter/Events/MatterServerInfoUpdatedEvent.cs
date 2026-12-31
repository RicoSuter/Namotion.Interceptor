namespace Namotion.Matter.Events;

/// <summary>The controller's information changed, for example after credentials were set.</summary>
/// <param name="ServerInfo">The new information.</param>
public sealed record MatterServerInfoUpdatedEvent(MatterServerInfo ServerInfo) : MatterControllerEvent;
