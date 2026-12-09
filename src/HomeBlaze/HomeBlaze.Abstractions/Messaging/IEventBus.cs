namespace HomeBlaze.Abstractions.Messaging;

/// <summary>
/// The events of all subjects in the object graph, as one stream. A subject publishes events by implementing
/// <see cref="IObservable{T}"/> of an <see cref="IEvent"/> type, and the bus relays them from the moment the subject
/// enters the graph until it leaves.
/// </summary>
/// <remarks>
/// An observer is called on the thread that publishes the event, in the order the source publishes its events, and may be
/// called while the object graph is changing, so it must return quickly and must not change the graph or block. Events
/// from different sources can arrive concurrently, so call <c>Synchronize()</c> before a stateful Rx operator such as
/// <c>Buffer</c> or <c>Throttle</c>. An observer that throws is logged and skipped: the publisher does not
/// see the exception and the other observers still receive the event. An error or completion of a source is not passed on.
/// </remarks>
public interface IEventBus : IObservable<SubjectEvent>
{
}
