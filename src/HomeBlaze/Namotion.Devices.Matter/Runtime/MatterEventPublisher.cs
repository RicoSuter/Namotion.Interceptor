using System.Reactive.Subjects;
using Microsoft.Extensions.Logging;

namespace Namotion.Devices.Matter.Runtime;

/// <summary>
/// Publishes to the observers of an event subject on the single event consumer: an observer that throws is logged and
/// does not end the connection, but the observers after it miss that value.
/// </summary>
internal static class MatterEventPublisher
{
    /// <summary>Publishes a value; an observer that throws is logged.</summary>
    public static void Publish<T>(Subject<T>? subject, T value, ILogger logger)
    {
        try
        {
            subject?.OnNext(value);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "An observer of a Matter event failed: {Event}.", value);
        }
    }

    /// <summary>Publishes a value to a subject that is created on the first subscription; an observer that throws is logged.</summary>
    public static void Publish<T>(ref Subject<T>? subject, T value, ILogger logger)
        => Publish(Volatile.Read(ref subject), value, logger);

    /// <summary>
    /// Replaces a subject that is created on the first subscription with a completed one, so that a later subscriber
    /// completes at once, and completes the subject it replaced; an observer that throws is logged.
    /// </summary>
    public static void Complete<T>(ref Subject<T>? subject, Subject<T> completed, ILogger logger)
    {
        var previous = Interlocked.Exchange(ref subject, completed);
        if (!ReferenceEquals(previous, completed))
        {
            Complete(previous, logger);
        }
    }

    /// <summary>Completes a subject; an observer that throws is logged.</summary>
    public static void Complete<T>(Subject<T>? subject, ILogger logger)
    {
        try
        {
            subject?.OnCompleted();
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "An observer of Matter events failed when they completed.");
        }
    }

    /// <summary>Creates a completed subject.</summary>
    public static Subject<T> CreateCompleted<T>()
    {
        var subject = new Subject<T>();
        subject.OnCompleted();
        return subject;
    }
}
