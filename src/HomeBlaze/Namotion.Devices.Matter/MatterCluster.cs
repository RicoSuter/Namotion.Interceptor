using System.Globalization;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Attributes;
using Namotion.Matter;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter;

/// <summary>
/// The base of the generated cluster subjects: one cluster of one endpoint, with the global attributes. Values are in
/// specification units and null when the cluster does not report them or the device is unavailable.
/// </summary>
[InterceptorSubject]
public abstract partial class MatterCluster
{
    private static readonly TimeSpan TimedRequestTimeout = TimeSpan.FromSeconds(10);

    // The owner, kept in a field: a tracked property would attach the node under its own cluster.
    private readonly MatterNode _node;

    private protected MatterCluster(MatterNode node, ushort endpoint)
    {
        _node = node;
        EndpointNumber = endpoint;
    }

    /// <summary>Gets the cluster ID.</summary>
    public abstract uint ClusterId { get; }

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
    protected string DeviceId => string.Create(CultureInfo.InvariantCulture, $"{_node.NodeId:X16}/{EndpointNumber}");

    /// <summary>Gets the IDs of the cluster-specific attributes.</summary>
    protected abstract ReadOnlySpan<uint> GetAttributeIds();

    /// <summary>Gets whether the feature bit is set in <see cref="FeatureMap"/>; false while the map is not reported.</summary>
    public bool HasFeature(uint feature) => FeatureMap is { } map && (map & feature) != 0;

    /// <summary>Applies an attribute value; a null value clears it, and an unknown attribute is ignored.</summary>
    /// <exception cref="FormatException">The value does not have the attribute's type.</exception>
    /// <exception cref="InvalidOperationException">The value does not have the attribute's type.</exception>
    internal void Apply(uint attributeId, MatterValue value) => ApplyAttribute(attributeId, value);

    /// <summary>Applies a node's attributes: values of this cluster that the snapshot does not hold become null.</summary>
    internal void ApplySnapshot(IReadOnlyDictionary<AttributePath, MatterValue> attributes, ILogger logger)
    {
        foreach (var attributeId in GetAttributeIds())
        {
            ApplyOrClear(attributeId, attributes.GetValueOrDefault(new AttributePath(EndpointNumber, ClusterId, attributeId)), logger);
        }

        foreach (var attributeId in GlobalAttributeIds())
        {
            ApplyOrClear(attributeId, attributes.GetValueOrDefault(new AttributePath(EndpointNumber, ClusterId, attributeId)), logger);
        }
    }

    /// <summary>Sets every value to null.</summary>
    internal void Clear()
    {
        foreach (var attributeId in GetAttributeIds())
        {
            ApplyAttribute(attributeId, default);
        }

        foreach (var attributeId in GlobalAttributeIds())
        {
            ApplyGlobalAttribute(attributeId, default);
        }
    }

    /// <summary>Publishes a Matter event of this cluster; returns it, or null for an event without a generated record.</summary>
    /// <exception cref="FormatException">The event payload does not have the event's fields.</exception>
    internal MatterEvent? HandleEvent(MatterNodeEventReceivedEvent nodeEvent, DateTimeOffset timestamp) => ApplyEvent(nodeEvent, timestamp);

    /// <summary>Applies a value of a cluster-specific attribute, or of a global attribute through <see cref="ApplyGlobalAttribute"/>.</summary>
    protected abstract void ApplyAttribute(uint attributeId, MatterValue value);

    /// <summary>Creates and publishes the record of a Matter event, or returns null for an unknown event.</summary>
    protected virtual MatterEvent? ApplyEvent(MatterNodeEventReceivedEvent nodeEvent, DateTimeOffset timestamp) => null;

    /// <summary>Applies a value of a global attribute; other attributes are ignored.</summary>
    protected void ApplyGlobalAttribute(uint attributeId, MatterValue value)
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
    /// <exception cref="InvalidOperationException">The controller is not connected.</exception>
    /// <exception cref="MatterException">The device rejected the command.</exception>
    protected Task<MatterValue> InvokeAsync(uint commandId, string commandName, IMatterPayload? payload, bool isTimed, CancellationToken cancellationToken)
        => _node.GetConnection().InvokeAsync(
            _node.NodeId, new CommandPath(EndpointNumber, ClusterId, commandId), commandName, payload, isTimed ? TimedRequestTimeout : null, cancellationToken);

    /// <summary>Writes an attribute of this cluster.</summary>
    /// <exception cref="InvalidOperationException">The controller is not connected.</exception>
    /// <exception cref="MatterException">The device rejected the write.</exception>
    protected Task WriteAttributeAsync(uint attributeId, IMatterPayload value, CancellationToken cancellationToken)
        => _node.GetConnection().WriteAttributeAsync(_node.NodeId, new AttributePath(EndpointNumber, ClusterId, attributeId), value, cancellationToken);

    protected static byte ToUInt8(int value, string parameterName) => (byte)CheckRange(value, byte.MinValue, byte.MaxValue, parameterName);

    protected static byte? ToUInt8(int? value, string parameterName) => value is { } item ? ToUInt8(item, parameterName) : null;

    protected static sbyte ToInt8(int value, string parameterName) => (sbyte)CheckRange(value, sbyte.MinValue, sbyte.MaxValue, parameterName);

    protected static sbyte? ToInt8(int? value, string parameterName) => value is { } item ? ToInt8(item, parameterName) : null;

    protected static ushort ToUInt16(int value, string parameterName) => (ushort)CheckRange(value, ushort.MinValue, ushort.MaxValue, parameterName);

    protected static ushort? ToUInt16(int? value, string parameterName) => value is { } item ? ToUInt16(item, parameterName) : null;

    protected static short ToInt16(int value, string parameterName) => (short)CheckRange(value, short.MinValue, short.MaxValue, parameterName);

    protected static short? ToInt16(int? value, string parameterName) => value is { } item ? ToInt16(item, parameterName) : null;

    protected static uint ToUInt32(long value, string parameterName) => (uint)CheckRange(value, uint.MinValue, uint.MaxValue, parameterName);

    protected static uint? ToUInt32(long? value, string parameterName) => value is { } item ? ToUInt32(item, parameterName) : null;

    private static ReadOnlySpan<uint> GlobalAttributeIds() =>
    [
        Globals.Attributes.GeneratedCommandList,
        Globals.Attributes.AcceptedCommandList,
        Globals.Attributes.AttributeList,
        Globals.Attributes.FeatureMap,
        Globals.Attributes.ClusterRevision
    ];

    private static IReadOnlyList<uint>? ReadIdList(MatterValue value) => value.IsNull ? null : value.GetList(static item => item.GetUInt32());

    private void ApplyOrClear(uint attributeId, MatterValue value, ILogger logger)
    {
        try
        {
            ApplyAttribute(attributeId, value);
        }
        catch (Exception exception) when (exception is FormatException or InvalidOperationException or OverflowException)
        {
            logger.LogWarning(exception, "Ignored the value of attribute {AttributeId} of cluster {ClusterId} on endpoint {Endpoint}.", attributeId, ClusterId, EndpointNumber);
            ApplyAttribute(attributeId, default);
        }
    }

    private static long CheckRange(long value, long minimum, long maximum, string parameterName)
        => value >= minimum && value <= maximum
            ? value
            : throw new ArgumentOutOfRangeException(parameterName, value, string.Create(CultureInfo.InvariantCulture, $"The value must be from {minimum} to {maximum}."));
}
