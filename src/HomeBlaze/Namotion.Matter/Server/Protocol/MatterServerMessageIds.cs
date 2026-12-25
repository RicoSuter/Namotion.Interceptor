using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace Namotion.Matter.Server.Protocol;

/// <summary>Reads the message ID of a message that cannot be read as a whole.</summary>
internal static class MatterServerMessageIds
{
    /// <summary>
    /// Finds the top-level <c>message_id</c> of a message that is not valid JSON or nests too deep for the parser,
    /// so the request it answers can fail; returns false when the text before the first error does not contain it.
    /// </summary>
    public static bool TryReadMessageId(ReadOnlySpan<byte> message, [NotNullWhen(true)] out string? messageId)
    {
        messageId = null;

        // Without a depth limit, so a message that nests too deep for the parser still yields its message ID.
        var reader = new Utf8JsonReader(message, new JsonReaderOptions { MaxDepth = int.MaxValue });
        try
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return false;
            }

            while (reader.Read())
            {
                if (reader.TokenType != JsonTokenType.PropertyName || reader.CurrentDepth != 1 || !reader.ValueTextEquals("message_id"u8))
                {
                    continue;
                }

                messageId = reader.Read() && reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
                return messageId is not null;
            }
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            // The message ID was not before the first error, or is not valid text, such as a lone surrogate.
        }

        return false;
    }
}
