using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using Namotion.Matter.Events;
using Namotion.Matter.Values;

namespace Namotion.Matter.Server.Protocol;

/// <summary>
/// Reads and writes the messages of the matterjs-server schema this client implements: requests, the server
/// information, request results and errors, and events. Reading an element of an unexpected shape or range throws an
/// exception that <see cref="IsReadFailure"/> recognizes.
/// </summary>
internal static class MatterServerMessages
{
    /// <summary>The oldest server schema version this client works with.</summary>
    internal const int MinimumServerSchemaVersion = 14;

    /// <summary>The schema version this client implements.</summary>
    internal const int ClientSchemaVersion = 15;

    /// <summary>Throws when this client does not support the server's schema version.</summary>
    /// <exception cref="NotSupportedException">The schema version is not supported.</exception>
    public static void ThrowIfUnsupported(MatterServerInfo serverInfo)
    {
        if (serverInfo.SchemaVersion < MinimumServerSchemaVersion)
        {
            throw new NotSupportedException(string.Create(CultureInfo.InvariantCulture,
                $"The Matter server has schema version {serverInfo.SchemaVersion}, older than the required {MinimumServerSchemaVersion}. Update the server."));
        }

        if (serverInfo.MinSupportedSchemaVersion > ClientSchemaVersion)
        {
            throw new NotSupportedException(string.Create(CultureInfo.InvariantCulture,
                $"The Matter server requires client schema version {serverInfo.MinSupportedSchemaVersion} or newer, this client implements {ClientSchemaVersion}. Update the client."));
        }
    }

    /// <summary>Writes a request message.</summary>
    public static ReadOnlyMemory<byte> WriteRequest(string messageId, string command, Action<Utf8JsonWriter>? writeArguments)
    {
        var buffer = new ArrayBufferWriter<byte>(256);
        using var writer = new Utf8JsonWriter(buffer);
        writer.WriteStartObject();
        writer.WriteString("message_id", messageId);
        writer.WriteString("command", command);
        if (writeArguments is not null)
        {
            writer.WritePropertyName("args");
            writer.WriteStartObject();
            writeArguments(writer);
            writer.WriteEndObject();
        }

        writer.WriteEndObject();
        writer.Flush();
        return buffer.WrittenMemory;
    }

    /// <summary>Receives and reads the information message the server sends first.</summary>
    /// <exception cref="WebSocketException">The server closed the connection before sending it.</exception>
    /// <exception cref="MatterException">The message could not be read, is not a text message or is too large.</exception>
    public static async Task<MatterServerInfo> ReceiveServerInfoAsync(MatterServerSocket socket, CancellationToken cancellationToken)
    {
        try
        {
            var message = await socket.ReceiveAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new WebSocketException("The Matter server closed the connection before sending its information.");
            using var document = JsonDocument.Parse(message);
            return ReadServerInfo(document.RootElement);
        }
        catch (Exception exception) when (exception is InvalidDataException || IsReadFailure(exception))
        {
            throw new MatterException("The Matter server's information could not be read.", exception);
        }
    }

    /// <summary>Gets whether an exception is one that parsing invalid JSON, or reading an element of an unexpected shape or range, throws.</summary>
    public static bool IsReadFailure(Exception exception) => exception switch
    {
        ObjectDisposedException => false,
        InvalidOperationException => true,
        JsonException => true,
        KeyNotFoundException => true,
        FormatException => true,
        OverflowException => true,
        IndexOutOfRangeException => true,
        _ => false
    };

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

    public static MatterServerInfo ReadServerInfo(JsonElement element) => new(
        element.GetProperty("schema_version").GetInt32(),
        element.GetProperty("min_supported_schema_version").GetInt32(),
        element.GetProperty("sdk_version").GetString() ?? "",
        element.GetProperty("wifi_credentials_set").GetBoolean(),
        element.GetProperty("thread_credentials_set").GetBoolean(),
        element.GetProperty("bluetooth_enabled").GetBoolean());

    /// <summary>Reads the error of a response that has an <c>error_code</c>.</summary>
    public static MatterException ReadError(JsonElement response)
    {
        var errorCode = (MatterErrorCode)response.GetProperty("error_code").GetInt32();
        var details = response.TryGetProperty("details", out var detailsElement) ? detailsElement.GetString() : null;
        var reason = response.TryGetProperty("reason", out var reasonElement) ? ReadCommissioningFailureReason(reasonElement.GetString()) : null;
        return new MatterException(
            errorCode,
            details ?? $"The Matter server answered with error {errorCode}.",
            ReadOptionalInt32(response, "status"),
            ReadOptionalInt32(response, "cluster_status"),
            reason);
    }

    /// <summary>Reads the nodes of a <c>start_listening</c> result; the attribute values are cloned.</summary>
    public static IReadOnlyList<MatterNode> ReadNodes(JsonElement result)
    {
        var clonedNodes = result.Clone();
        var nodes = new List<MatterNode>(clonedNodes.GetArrayLength());
        foreach (var node in clonedNodes.EnumerateArray())
        {
            nodes.Add(ReadClonedNode(node));
        }

        return nodes;
    }

    /// <summary>Reads a node, such as the result of <c>commission_with_code</c>; the attribute values are cloned.</summary>
    public static MatterNode ReadNode(JsonElement node) => ReadClonedNode(node.Clone());

    /// <summary>Reads the result of <c>get_node</c> as the event that delivers it; the attribute values are cloned.</summary>
    public static MatterControllerEvent ReadRefreshedNode(JsonElement result) => new MatterNodeUpdatedEvent(ReadNode(result));

    /// <summary>Reads the result of <c>parse_onboarding_payload</c>.</summary>
    public static IReadOnlyList<MatterOnboardingPayload> ReadOnboardingPayloads(JsonElement result)
    {
        if (result.GetProperty("type").GetString() == "manual")
        {
            return [ReadOnboardingPayload(result)];
        }

        var payloads = new List<MatterOnboardingPayload>();
        foreach (var payload in result.GetProperty("payloads").EnumerateArray())
        {
            payloads.Add(ReadOnboardingPayload(payload));
        }

        return payloads;
    }

    /// <summary>Reads a command response as a cloned value, or a null value when the command has none.</summary>
    public static MatterValue ReadValue(JsonElement result) =>
        result.ValueKind == JsonValueKind.Undefined ? default : new MatterValue(result.Clone());

    /// <summary>
    /// Reads the statuses a device answered a write with; returns the rejection of the first one other than success,
    /// or null. A result that is not a status list has no statuses.
    /// </summary>
    public static MatterException? ReadWriteRejection(JsonElement result, ulong nodeId, AttributePath path)
    {
        if (result.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var entry in result.EnumerateArray())
        {
            var status = entry.GetProperty("Status").GetInt32();
            if (status != 0)
            {
                return new MatterException(
                    MatterErrorCode.Unknown,
                    string.Create(CultureInfo.InvariantCulture, $"Node {nodeId} rejected the write to {path} with status 0x{status:X2}."),
                    status,
                    ReadOptionalInt32(entry, "ClusterStatus"));
            }
        }

        return null;
    }

    /// <summary>Reads a node from a cloned element, so its attribute values stay valid.</summary>
    private static MatterNode ReadClonedNode(JsonElement clonedNode)
    {
        var attributes = new Dictionary<AttributePath, MatterValue>();
        foreach (var attribute in clonedNode.GetProperty("attributes").EnumerateObject())
        {
            if (AttributePath.TryParse(JsonMarshal.GetRawUtf8PropertyName(attribute), out var path))
            {
                attributes[path] = new MatterValue(attribute.Value);
            }
        }

        // Every node of a server with schema version 14 or newer has it, an empty object while the server has no structure
        // for the node yet.
        if (!clonedNode.TryGetProperty("endpoint_parents", out var parents) || parents.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException("The node has no endpoint_parents object, which matterjs-server sends since schema version 14.");
        }

        var endpointParents = new Dictionary<ushort, ushort>();
        foreach (var parent in parents.EnumerateObject())
        {
            if (ushort.TryParse(parent.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var endpoint) &&
                parent.Value.ValueKind == JsonValueKind.Number && parent.Value.TryGetUInt16(out var parentEndpoint))
            {
                endpointParents[endpoint] = parentEndpoint;
            }
        }

        return new MatterNode(
            clonedNode.GetProperty("node_id").GetUInt64(),
            clonedNode.GetProperty("available").GetBoolean(),
            attributes,
            endpointParents);
    }

    private static MatterOnboardingPayload ReadOnboardingPayload(JsonElement payload) => new(
        payload.GetProperty("setup_pin_code").GetUInt32(),
        payload.TryGetProperty("discriminator", out var discriminator) ? discriminator.GetUInt16() : null,
        payload.TryGetProperty("short_discriminator", out var shortDiscriminator) ? shortDiscriminator.GetByte() : null,
        payload.TryGetProperty("vendor_id", out var vendorId) ? vendorId.GetUInt16() : null,
        payload.TryGetProperty("product_id", out var productId) ? productId.GetUInt16() : null,
        payload.TryGetProperty("discovery_capabilities", out var capabilities) ? (MatterDiscoveryCapabilities)capabilities.GetInt32() : null);

    private static MatterCommissioningFailureReason? ReadCommissioningFailureReason(string? reason) => reason switch
    {
        null => null,
        "not-discovered" => MatterCommissioningFailureReason.NotDiscovered,
        "passcode-mismatch" => MatterCommissioningFailureReason.PasscodeMismatch,
        "invalid-payload" => MatterCommissioningFailureReason.InvalidPayload,
        "attestation-rejected" => MatterCommissioningFailureReason.AttestationRejected,
        "timeout" => MatterCommissioningFailureReason.Timeout,
        _ => MatterCommissioningFailureReason.Other
    };

    private static int? ReadOptionalInt32(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : null;
}
