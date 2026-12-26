using System.Text.Json;
using Microsoft.Extensions.Logging;
using Namotion.Matter.Events;

namespace Namotion.Matter.Server.Protocol;

/// <summary>
/// Handles the messages the receive loop reads: completes the request a response answers by <c>message_id</c> and
/// hands each event this client knows to the owner. A message that cannot be read is logged and skipped, unless it
/// answers a request, which then fails with <see cref="MatterException"/>.
/// </summary>
internal sealed class MatterServerMessageHandler(
    MatterServerPendingRequests pendingRequests, Action<MatterControllerEvent> handleEvent, ILogger? logger)
{
    /// <summary>Handles one message; returns false when the server announced its shutdown.</summary>
    public bool Handle(ReadOnlyMemory<byte> message)
    {
        JsonDocument document;
        try
        {
            // The document references the socket's buffer, which the next receive overwrites: everything kept is cloned.
            document = JsonDocument.Parse(message);
        }
        catch (JsonException exception)
        {
            // An answer that is not valid JSON, or nests too deep, fails its request instead of letting it time out.
            if (!MatterServerMessageIds.TryReadMessageId(message.Span, out var messageId) || !pendingRequests.TryFailUnreadable(messageId, exception))
            {
                logger?.LogWarning(exception, "Ignored a Matter server message that is not valid JSON.");
            }

            return true;
        }

        using (document)
        {
            try
            {
                var root = document.RootElement;
                if (root.TryGetProperty("message_id", out var messageId))
                {
                    if (!pendingRequests.TryComplete(messageId, root))
                    {
                        logger?.LogDebug("Ignored a Matter server response that nothing waits for.");
                    }
                }
                else if (root.TryGetProperty("event", out var eventName))
                {
                    return HandleEvent(eventName, root);
                }
                else
                {
                    logger?.LogDebug("Ignored a Matter server message that is neither a response nor an event.");
                }
            }
            catch (Exception exception) when (MatterServerMessages.IsReadFailure(exception))
            {
                logger?.LogWarning(exception, "Ignored a Matter server message that could not be read.");
            }
        }

        return true;
    }

    /// <summary>Handles an event message; returns false when the server announced its shutdown.</summary>
    private bool HandleEvent(JsonElement eventName, JsonElement root)
    {
        if (eventName.ValueEquals("server_shutdown"u8))
        {
            return false;
        }

        if (MatterServerEvents.ReadEvent(eventName, root.GetProperty("data")) is { } controllerEvent)
        {
            handleEvent(controllerEvent);
        }
        else if (logger?.IsEnabled(LogLevel.Debug) == true)
        {
            logger.LogDebug("Ignored the Matter server event {EventName}.", eventName.GetString());
        }

        return true;
    }
}
