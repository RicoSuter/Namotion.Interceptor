using Microsoft.Extensions.Logging;

namespace HomeBlaze.Authentication.Components.Permissions;

/// <summary>
/// The handlers of a change event of a circuit, raised so that a failing handler, such as one of a component, skips no
/// other handler, such as the one that narrows the permissions after a role was removed. Thread-safe.
/// </summary>
/// <remarks>
/// A list rather than a delegate, whose removal copies all of its handlers: every widget of a page subscribes, so leaving
/// a page would allocate with the square of its widgets.
/// </remarks>
internal sealed partial class ChangedHandlers
{
    private readonly Lock _lock = new();
    private readonly List<Action> _handlers = [];

    /// <summary>Adds <paramref name="handler"/>, which runs once for each time it was added.</summary>
    public void Add(Action? handler)
    {
        if (handler is null)
        {
            return;
        }

        lock (_lock)
        {
            _handlers.Add(handler);
        }
    }

    /// <summary>Removes <paramref name="handler"/> once, if it was added.</summary>
    public void Remove(Action? handler)
    {
        if (handler is null)
        {
            return;
        }

        lock (_lock)
        {
            _handlers.Remove(handler);
        }
    }

    /// <summary>
    /// Invokes the handlers added at this moment in their order, outside the lock, logging the exception of each one that
    /// throws.
    /// </summary>
    public void Raise(ILogger logger, string source)
    {
        Action[] handlers;
        lock (_lock)
        {
            handlers = [.. _handlers];
        }

        foreach (var handler in handlers)
        {
            try
            {
                handler();
            }
            catch (Exception exception)
            {
                LogHandlerFailed(logger, source, exception);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "A handler of the change of {Source} failed; the other handlers still ran.")]
    private static partial void LogHandlerFailed(ILogger logger, string source, Exception exception);
}
