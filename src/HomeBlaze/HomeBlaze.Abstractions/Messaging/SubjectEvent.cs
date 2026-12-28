using Namotion.Interceptor;

namespace HomeBlaze.Abstractions.Messaging;

/// <summary>An event together with the subject that published it.</summary>
/// <param name="Source">The subject that published the event.</param>
/// <param name="Event">The event.</param>
public readonly record struct SubjectEvent(IInterceptorSubject Source, IEvent Event);
