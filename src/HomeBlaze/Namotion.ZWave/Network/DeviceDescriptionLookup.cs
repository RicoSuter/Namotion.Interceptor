using Microsoft.Extensions.Logging;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.DeviceDatabase;

namespace Namotion.ZWave.Network;

/// <summary>
/// Finds a node's description in the device database. The lookup runs off the dispatch loop, as the first one loads the
/// embedded index; only its result is applied there.
/// </summary>
internal static class DeviceDescriptionLookup
{
    /// <summary>
    /// Finds the description of the node's identity and firmware version; null when the identity is not known or the
    /// database does not know the product. The SDK version is not known, so a condition on it is false.
    /// </summary>
    public static ZWaveDeviceDescription? Find(ZWaveNode node) =>
        node.Endpoints[0].GetCapabilityReport<ManufacturerSpecificReport>() is { } identity
            ? Find(identity, node.FirmwareVersion)
            : null;

    /// <summary>
    /// Gives the controller's own node its identity, the manufacturer, product type and product ID of the Serial API
    /// capabilities, as a Manufacturer Specific capability report, and the description of that identity, without radio
    /// traffic. Does nothing when the controller does not list its own node.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    public static async Task ApplyOwnIdentityAsync(ZWaveNetwork network, ushort manufacturerId, ushort productType, ushort productId)
    {
        if (!network.Nodes.TryGetValue(network.OwnNodeId, out var node))
        {
            return;
        }

        var identity = new ManufacturerSpecificReport { ManufacturerId = manufacturerId, ProductTypeId = productType, ProductId = productId };
        var description = Find(identity, firmwareVersion: null);
        await network.InvokeAsync(() =>
        {
            var root = node.Endpoints[0];
            root.State = root.State.WithCapabilityReports(ZWaveCommandClassId.ManufacturerSpecific, [identity]);
            node.State = node.State with { DeviceDescription = description };
        }).ConfigureAwait(false);
    }

    /// <summary>Logs the node's description, or that the database does not know the node.</summary>
    public static void Log(ILogger logger, ZWaveNode node, ZWaveDeviceDescription? description)
    {
        if (description is not null)
        {
            logger.TryLog(LogLevel.Information, null, "Node {NodeId} is {Manufacturer} {Label}: {Description}.", node.Id, description.Manufacturer, description.Label, description.Description);
        }
        else if (node.ManufacturerId is { } manufacturerId)
        {
            logger.TryLog(LogLevel.Information, null, "The device database does not know node {NodeId}: manufacturer 0x{ManufacturerId:X4}, product type 0x{ProductType:X4}, product 0x{ProductId:X4}.", node.Id, manufacturerId, node.ProductType, node.ProductId);
        }
    }

    private static ZWaveDeviceDescription? Find(ManufacturerSpecificReport identity, ZWaveVersion? firmwareVersion) =>
        ZWaveDeviceDatabase.TryFind(identity.ManufacturerId, identity.ProductTypeId, identity.ProductId, firmwareVersion, sdkVersion: null, out var description)
            ? description
            : null;
}
