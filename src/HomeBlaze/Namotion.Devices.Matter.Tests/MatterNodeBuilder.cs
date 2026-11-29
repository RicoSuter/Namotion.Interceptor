using System.Globalization;
using System.Text.Json.Nodes;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter.Tests;

/// <summary>Builds a node as matterjs-server sends it: endpoint 0 with Basic Information, and endpoints with their parents.</summary>
internal sealed class MatterNodeBuilder
{
    private readonly ulong _nodeId;
    private readonly JsonObject _attributes = new();
    private readonly JsonObject _parents = new();
    private bool _available = true;

    public MatterNodeBuilder(ulong nodeId, string productName = "Test Product")
    {
        _nodeId = nodeId;
        SetDescriptor(0, [DeviceTypes.RootNode], [BasicInformation.Id]);
        Attribute(0, BasicInformation.Id, BasicInformation.Attributes.VendorName, "Test Vendor");
        Attribute(0, BasicInformation.Id, BasicInformation.Attributes.ProductName, productName);
    }

    /// <summary>Creates node 7 with an On/Off Light on endpoint 1 that is on.</summary>
    public static MatterNodeBuilder CreateLight() => new MatterNodeBuilder(7)
        .Endpoint(1, 0, [DeviceTypes.OnOffLight], OnOff.Id)
        .Attribute(1, OnOff.Id, OnOff.Attributes.OnOff, true);

    /// <summary>Adds an endpoint with its parent, device types and server clusters; the Descriptor is added to the clusters.</summary>
    public MatterNodeBuilder Endpoint(ushort endpoint, ushort parent, uint[] deviceTypes, params uint[] clusters)
    {
        SetDescriptor(endpoint, deviceTypes, clusters);
        _parents[endpoint.ToString(CultureInfo.InvariantCulture)] = parent;
        return this;
    }

    public MatterNodeBuilder Attribute(ushort endpoint, uint cluster, uint attribute, JsonNode? value)
    {
        _attributes[string.Create(CultureInfo.InvariantCulture, $"{endpoint}/{cluster}/{attribute}")] = value;
        return this;
    }

    public MatterNodeBuilder Unavailable()
    {
        _available = false;
        return this;
    }

    public JsonObject Build() => new()
    {
        ["node_id"] = _nodeId,
        ["available"] = _available,
        ["is_bridge"] = false,
        ["attributes"] = _attributes.DeepClone(),
        ["endpoint_parents"] = _parents.DeepClone()
    };

    private void SetDescriptor(ushort endpoint, uint[] deviceTypes, uint[] clusters)
    {
        Attribute(endpoint, Descriptor.Id, Descriptor.Attributes.DeviceTypeList,
            new JsonArray(deviceTypes.Select(type => (JsonNode)new JsonObject { ["0"] = type, ["1"] = 1 }).ToArray()));
        Attribute(endpoint, Descriptor.Id, Descriptor.Attributes.ServerList,
            new JsonArray(clusters.Prepend(Descriptor.Id).Select(cluster => (JsonNode)JsonValue.Create(cluster)).ToArray()));
        Attribute(endpoint, Descriptor.Id, Descriptor.Attributes.PartsList, new JsonArray());
    }
}
