using Microsoft.Extensions.Logging;

namespace Namotion.ZWave.Network;

/// <summary>
/// Raises an event handler by handler, so that a throwing handler is logged and the next handlers still run.
/// </summary>
internal static class EventInvoker
{
    public static void Raise<TEventArgs>(EventHandler<TEventArgs>? handler, object sender, TEventArgs args, ILogger logger)
    {
        foreach (var target in Delegate.EnumerateInvocationList(handler))
        {
            try
            {
                target(sender, args);
            }
            catch (Exception exception)
            {
                logger.TryLog(LogLevel.Warning, exception, "An event handler of {EventArgs} threw.", typeof(TEventArgs).Name);
            }
        }
    }
}
