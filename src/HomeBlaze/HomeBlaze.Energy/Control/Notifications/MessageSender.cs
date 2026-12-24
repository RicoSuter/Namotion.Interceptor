using HomeBlaze.Abstractions.Messaging;
using HomeBlaze.Energy.Configuration.Notifications;
using Microsoft.Extensions.Logging;

namespace HomeBlaze.Energy.Control.Notifications;

/// <summary>
/// Sends messages to the recipients of an energy manager.
/// </summary>
/// <param name="manager">The manager.</param>
/// <param name="logger">The logger of the manager.</param>
internal sealed class MessageSender(EnergyManager manager, ILogger logger)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Completes when no message is on the way.
    /// </summary>
    public Task Completion { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// Sends a message to all recipients at the same time. Nobody waits for a slow one, and an error is only logged.
    /// </summary>
    /// <param name="text">The message.</param>
    /// <param name="priority">How urgent it is.</param>
    /// <param name="cancellationToken">Ends the sending.</param>
    /// <returns>Whether the message has reached at least one recipient.</returns>
    public Task<bool> SendAsync(string text, NotificationPriority priority, CancellationToken cancellationToken)
    {
        var notification = new Notification { Title = manager.GetTitle(), Message = text, Priority = priority };
        var publishers = NotificationRecipients.Find(manager);

        // Not on the thread of the control, whatever a publisher does before its first await.
        var delivery = Task.Run(
            async () =>
            {
                var results = await Task.WhenAll(publishers.Select(publisher => SendAsync(publisher, notification, cancellationToken))).ConfigureAwait(false);
                return results.Contains(true);
            },
            CancellationToken.None);
        Completion = Task.WhenAll(Completion, delivery);
        return delivery;
    }

    private async Task<bool> SendAsync(INotificationPublisher publisher, Notification notification, CancellationToken cancellationToken)
    {
        try
        {
            await publisher.SendNotificationAsync(notification, cancellationToken)
                .WaitAsync(Timeout, manager.TimeProvider, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "A message of the energy manager {Title} could not be sent.", manager.Title);
            return false;
        }
    }
}
