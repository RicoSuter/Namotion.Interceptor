using System.Runtime.InteropServices;
using System.Text.Json;
using Namotion.Matter.Events;
using Namotion.Matter.Values;

namespace Namotion.Matter.Server.Protocol;

/// <summary>Reads matterjs-server events; every element an event keeps is cloned.</summary>
internal static class MatterServerEvents
{
    /// <summary>Reads an event by its name element; returns null for an event this client does not know.</summary>
    public static MatterControllerEvent? ReadEvent(JsonElement name, JsonElement data)
    {
        // Attribute updates are by far the most frequent event, so they are checked first.
        if (name.ValueEquals("attribute_updated"u8))
        {
            return new MatterAttributeUpdatedEvent(data[0].GetUInt64(), ReadAttributePath(data[1]), new MatterValue(data[2].Clone()));
        }

        if (name.ValueEquals("node_event"u8))
        {
            return new MatterNodeEventReceivedEvent(
                data.GetProperty("node_id").GetUInt64(),
                new EventPath(
                    data.GetProperty("endpoint_id").GetUInt16(),
                    data.GetProperty("cluster_id").GetUInt32(),
                    data.GetProperty("event_id").GetUInt32()),
                data.GetProperty("event_number").GetUInt64(),
                data.GetProperty("priority").GetByte(),
                data.GetProperty("timestamp").GetInt64(),
                (MatterEventTimestampType)data.GetProperty("timestamp_type").GetInt32(),
                new MatterValue(data.GetProperty("data").Clone()));
        }

        if (name.ValueEquals("node_updated"u8))
        {
            return new MatterNodeUpdatedEvent(MatterServerMessages.ReadNode(data));
        }

        if (name.ValueEquals("node_added"u8))
        {
            return new MatterNodeAddedEvent(MatterServerMessages.ReadNode(data));
        }

        if (name.ValueEquals("node_removed"u8))
        {
            return new MatterNodeRemovedEvent(data.GetUInt64());
        }

        return name.ValueEquals("server_info_updated"u8) ? new MatterServerInfoUpdatedEvent(MatterServerMessages.ReadServerInfo(data)) : null;
    }

    /// <summary>Reads an attribute path from its UTF-8 text without allocating; a path with escapes is malformed.</summary>
    /// <exception cref="FormatException">The element is not a string with a valid attribute path.</exception>
    private static AttributePath ReadAttributePath(JsonElement element)
    {
        // The raw value includes the quotes.
        if (element.ValueKind == JsonValueKind.String && AttributePath.TryParse(JsonMarshal.GetRawUtf8Value(element)[1..^1], out var path))
        {
            return path;
        }

        throw new FormatException($"'{element}' is not an attribute path of the form endpoint/cluster/attribute.");
    }
}
