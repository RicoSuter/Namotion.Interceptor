using System.Globalization;
using HomeBlaze.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.Matter.Runtime;
using Namotion.Interceptor.Attributes;
using Namotion.Matter;
using Namotion.Matter.Clusters;
using Namotion.Matter.Events;
using Namotion.Matter.Values;

namespace Namotion.Devices.Matter;

/// <summary>
/// The base of the generated cluster subjects: one cluster of one endpoint, with the global attributes, which are not
/// state. Values are in specification units unless their summary names a HomeBlaze unit, and null when the cluster
/// does not report them or the device is unavailable.
/// </summary>
[InterceptorSubject]
public abstract partial class MatterCluster : ITitleProvider
{
    private static readonly TimeSpan TimedRequestTimeout = TimeSpan.FromSeconds(10);

    private static readonly IReadOnlyDictionary<AttributePath, MatterValue> EmptySnapshot = new Dictionary<AttributePath, MatterValue>();

    // Replaces the events of a removed cluster, so that a later subscriber completes at once.
    private static readonly MatterEventSubject<MatterEvent> CompletedEvents = MatterEventSubject<MatterEvent>.CreateCompleted();

    // The owner, kept in a field: a tracked property would attach the node under its own cluster.
    private readonly MatterNode _node;

    // Created on the first subscription; published to and completed by the event consumer only.
    private MatterEventSubject<MatterEvent>? _events;

    private protected MatterCluster(MatterNode node, ushort endpoint)
    {
        _node = node;
        EndpointNumber = endpoint;
    }

    /// <summary>Gets the cluster ID.</summary>
    public abstract uint ClusterId { get; }

    /// <summary>Gets the cluster name of the matter.js data model as words, such as <c>On/off</c> for <c>OnOff</c>.</summary>
    public abstract string Title { get; }

    /// <summary>Gets the endpoint number.</summary>
    public ushort EndpointNumber { get; }

    /// <summary>GeneratedCommandList (0xFFF8), or null when not reported.</summary>
    public partial IReadOnlyList<uint>? GeneratedCommandList { get; internal set; }

    /// <summary>AcceptedCommandList (0xFFF9), or null when not reported.</summary>
    public partial IReadOnlyList<uint>? AcceptedCommandList { get; internal set; }

    /// <summary>AttributeList (0xFFFB), or null when not reported.</summary>
    public partial IReadOnlyList<uint>? AttributeList { get; internal set; }

    /// <summary>FeatureMap (0xFFFC), or null when not reported.</summary>
    public partial uint? FeatureMap { get; internal set; }

    /// <summary>ClusterRevision (0xFFFD), or null when not reported.</summary>
    public partial ushort? ClusterRevision { get; internal set; }

    /// <summary>Gets the ID that events of this cluster carry as <c>DeviceId</c>: the node ID in hex and the endpoint number.</summary>
    private protected string DeviceId => string.Create(CultureInfo.InvariantCulture, $"{_node.NodeId:X16}/{EndpointNumber}");

    /// <summary>Gets the Matter events of this cluster, published after the cluster applied them; every observer gets every event.</summary>
    private protected MatterEventSubject<MatterEvent> Events => LazyInitializer.EnsureInitialized(ref _events);

    /// <summary>Gets whether the feature bit is set in <see cref="FeatureMap"/>; false while the map is not reported.</summary>
    public bool HasFeature(uint feature) => FeatureMap is { } map && (map & feature) != 0;

    /// <summary>Gets the IDs of the cluster-specific attributes.</summary>
    internal abstract ReadOnlySpan<uint> GetAttributeIds();

    /// <summary>Applies an attribute value, cluster-specific or global; a null value clears it, and an unknown attribute is ignored.</summary>
    /// <exception cref="InvalidOperationException">The value is of another kind than the attribute, such as text for a number.</exception>
    /// <exception cref="FormatException">The value does not fit the attribute's type, such as a number out of its range or a struct without a mandatory field.</exception>
    internal abstract void ApplyAttribute(uint attributeId, MatterValue value);

    /// <summary>Applies a node's attributes: values of this cluster that the snapshot does not hold become null.</summary>
    internal void ApplySnapshot(IReadOnlyDictionary<AttributePath, MatterValue> attributes, ILogger logger)
    {
        ApplySnapshot(GetAttributeIds(), attributes, logger);
        ApplySnapshot(GlobalAttributeIds(), attributes, logger);
    }

    /// <summary>Sets every value to null.</summary>
    internal void Clear() => ApplySnapshot(EmptySnapshot, NullLogger.Instance);

    /// <summary>
    /// Creates the record of a Matter event and publishes it, logging an observer that throws; returns it, or null for an
    /// event without a generated record.
    /// </summary>
    /// <exception cref="FormatException">The event payload does not have the event's fields.</exception>
    internal MatterEvent? ApplyEvent(MatterNodeEventReceivedEvent nodeEvent, DateTimeOffset timestamp, ILogger logger)
    {
        var matterEvent = CreateEvent(nodeEvent, timestamp);
        if (matterEvent is not null)
        {
            Volatile.Read(ref _events)?.Publish(matterEvent, logger);
        }

        return matterEvent;
    }

    /// <summary>Completes the events once the cluster is removed, so that its observers do not wait on a cluster that receives none.</summary>
    internal void CompleteEvents(ILogger logger)
    {
        var events = Interlocked.Exchange(ref _events, CompletedEvents);
        if (!ReferenceEquals(events, CompletedEvents))
        {
            events?.Complete(logger);
        }
    }

    /// <summary>Creates the record of a Matter event, or returns null for an unknown event.</summary>
    /// <exception cref="FormatException">The event payload does not have the event's fields.</exception>
    private protected virtual MatterEvent? CreateEvent(MatterNodeEventReceivedEvent nodeEvent, DateTimeOffset timestamp) => null;

    /// <summary>Applies a value of a global attribute; other attributes are ignored.</summary>
    private protected void ApplyGlobalAttribute(uint attributeId, MatterValue value)
    {
        switch (attributeId)
        {
            case Globals.Attributes.GeneratedCommandList:
                GeneratedCommandList = ReadIdList(value);
                break;
            case Globals.Attributes.AcceptedCommandList:
                AcceptedCommandList = ReadIdList(value);
                break;
            case Globals.Attributes.AttributeList:
                AttributeList = ReadIdList(value);
                break;
            case Globals.Attributes.FeatureMap:
                FeatureMap = value.IsNull ? null : value.GetUInt32();
                break;
            case Globals.Attributes.ClusterRevision:
                ClusterRevision = value.IsNull ? null : value.GetUInt16();
                break;
        }
    }

    /// <summary>Invokes a command of this cluster.</summary>
    /// <exception cref="InvalidOperationException">The controller is not connected, or its connection ended.</exception>
    /// <exception cref="MatterException">The device rejected the command.</exception>
    private protected Task<MatterValue> InvokeAsync(uint commandId, string commandName, IMatterPayload? payload, CancellationToken cancellationToken, bool isTimed = false)
        => _node.Controller.RequestAsync(connection => connection.InvokeAsync(
            _node.NodeId, new CommandPath(EndpointNumber, ClusterId, commandId), commandName, payload, isTimed ? TimedRequestTimeout : null, cancellationToken));

    /// <summary>Writes an attribute of this cluster.</summary>
    /// <exception cref="InvalidOperationException">The controller is not connected, or its connection ended.</exception>
    /// <exception cref="MatterException">The device rejected the write.</exception>
    private protected Task WriteAttributeAsync(uint attributeId, IMatterPayload value, CancellationToken cancellationToken)
        => _node.Controller.RequestAsync(connection => connection.WriteAttributeAsync(
            _node.NodeId, new AttributePath(EndpointNumber, ClusterId, attributeId), value, cancellationToken));

    /// <summary>Writes an unsigned integer, enum or bitmap attribute; null writes null.</summary>
    /// <inheritdoc cref="WriteAttributeAsync(uint, IMatterPayload, CancellationToken)" path="/exception" />
    private protected Task WriteAttributeAsync(uint attributeId, ulong? value, CancellationToken cancellationToken)
        => WriteAttributeAsync(attributeId, new UInt64Payload(value), cancellationToken);

    /// <summary>Writes a signed integer attribute; null writes null.</summary>
    /// <inheritdoc cref="WriteAttributeAsync(uint, IMatterPayload, CancellationToken)" path="/exception" />
    private protected Task WriteAttributeAsync(uint attributeId, long? value, CancellationToken cancellationToken)
        => WriteAttributeAsync(attributeId, new Int64Payload(value), cancellationToken);

    /// <summary>Writes a boolean attribute; null writes null.</summary>
    /// <inheritdoc cref="WriteAttributeAsync(uint, IMatterPayload, CancellationToken)" path="/exception" />
    private protected Task WriteAttributeAsync(uint attributeId, bool? value, CancellationToken cancellationToken)
        => WriteAttributeAsync(attributeId, new BooleanPayload(value), cancellationToken);

    /// <summary>Writes a string attribute; null writes null.</summary>
    /// <inheritdoc cref="WriteAttributeAsync(uint, IMatterPayload, CancellationToken)" path="/exception" />
    private protected Task WriteAttributeAsync(uint attributeId, string? value, CancellationToken cancellationToken)
        => WriteAttributeAsync(attributeId, new StringPayload(value), cancellationToken);

    private protected static byte ToUInt8(int value, string parameterName) => (byte)CheckRange(value, byte.MinValue, byte.MaxValue, parameterName);

    private protected static byte? ToUInt8(int? value, string parameterName) => value is { } item ? ToUInt8(item, parameterName) : null;

    private protected static sbyte ToInt8(int value, string parameterName) => (sbyte)CheckRange(value, sbyte.MinValue, sbyte.MaxValue, parameterName);

    private protected static sbyte? ToInt8(int? value, string parameterName) => value is { } item ? ToInt8(item, parameterName) : null;

    private protected static ushort ToUInt16(int value, string parameterName) => (ushort)CheckRange(value, ushort.MinValue, ushort.MaxValue, parameterName);

    private protected static ushort? ToUInt16(int? value, string parameterName) => value is { } item ? ToUInt16(item, parameterName) : null;

    private protected static short ToInt16(int value, string parameterName) => (short)CheckRange(value, short.MinValue, short.MaxValue, parameterName);

    private protected static short? ToInt16(int? value, string parameterName) => value is { } item ? ToInt16(item, parameterName) : null;

    private protected static uint ToUInt32(long value, string parameterName) => (uint)CheckRange(value, uint.MinValue, uint.MaxValue, parameterName);

    private protected static uint? ToUInt32(long? value, string parameterName) => value is { } item ? ToUInt32(item, parameterName) : null;

    private static ReadOnlySpan<uint> GlobalAttributeIds() =>
    [
        Globals.Attributes.GeneratedCommandList,
        Globals.Attributes.AcceptedCommandList,
        Globals.Attributes.AttributeList,
        Globals.Attributes.FeatureMap,
        Globals.Attributes.ClusterRevision
    ];

    private static IReadOnlyList<uint>? ReadIdList(MatterValue value) => value.IsNull ? null : value.GetList(static item => item.GetUInt32());

    private void ApplySnapshot(ReadOnlySpan<uint> attributeIds, IReadOnlyDictionary<AttributePath, MatterValue> attributes, ILogger logger)
    {
        foreach (var attributeId in attributeIds)
        {
            try
            {
                ApplyAttribute(attributeId, attributes.GetValueOrDefault(new AttributePath(EndpointNumber, ClusterId, attributeId)));
            }
            catch (Exception exception) when (exception is FormatException or InvalidOperationException or OverflowException)
            {
                logger.LogWarning(exception, "Ignored the value of attribute {AttributeId} of cluster {ClusterId} on endpoint {Endpoint}.", attributeId, ClusterId, EndpointNumber);
                ApplyAttribute(attributeId, default);
            }
        }
    }

    private static long CheckRange(long value, long minimum, long maximum, string parameterName)
        => value >= minimum && value <= maximum
            ? value
            : throw new ArgumentOutOfRangeException(parameterName, value, string.Create(CultureInfo.InvariantCulture, $"The value must be from {minimum} to {maximum}."));

    private sealed class UInt64Payload(ulong? value) : IMatterPayload
    {
        public void Write(IMatterValueWriter writer)
        {
            if (value is { } item)
            {
                writer.WriteUInt64(item);
            }
            else
            {
                writer.WriteNull();
            }
        }
    }

    private sealed class Int64Payload(long? value) : IMatterPayload
    {
        public void Write(IMatterValueWriter writer)
        {
            if (value is { } item)
            {
                writer.WriteInt64(item);
            }
            else
            {
                writer.WriteNull();
            }
        }
    }

    private sealed class BooleanPayload(bool? value) : IMatterPayload
    {
        public void Write(IMatterValueWriter writer)
        {
            if (value is { } item)
            {
                writer.WriteBoolean(item);
            }
            else
            {
                writer.WriteNull();
            }
        }
    }

    private sealed class StringPayload(string? value) : IMatterPayload
    {
        public void Write(IMatterValueWriter writer)
        {
            if (value is not null)
            {
                writer.WriteString(value);
            }
            else
            {
                writer.WriteNull();
            }
        }
    }
}
