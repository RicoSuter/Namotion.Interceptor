using System.Collections.Concurrent;
using System.Globalization;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using System.Text.Json.Nodes;
using Namotion.Interceptor;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Change;
using Namotion.Matter.Clusters;
using Namotion.Matter.Testing;

namespace Namotion.Devices.Matter.Tests;

public class MatterNodeSignalStrengthTests
{
    [Fact]
    public async Task WhenNodeHasNoThreadNetworkDiagnostics_ThenSignalStrengthIsNull()
    {
        // Act
        await using var session = await MatterTestSession.StartAsync(MatterNodeBuilder.CreateLight().Build());

        // Assert
        Assert.Null(session.Controller.Nodes[7].SignalStrength);
    }

    [Fact]
    public async Task WhenEndDeviceReportsItsNeighborTable_ThenSignalStrengthIsItsParentsAverageRssi()
    {
        // Act
        await using var session = await MatterTestSession.StartAsync(CreateThreadNode(CreateNeighborJson(averageRssi: -62, lastRssi: -63)).Build());

        // Assert
        Assert.Equal(-62, session.Controller.Nodes[5].SignalStrength);
    }

    [Fact]
    public async Task WhenNeighborTableChanges_ThenSignalStrengthIsUpdated()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateThreadNode(CreateNeighborJson(averageRssi: -62, lastRssi: -63)).Build());
        var node = session.Controller.Nodes[5];
        using var subscription = ObserveSignalStrength(node, out var changes);
        var path = string.Create(CultureInfo.InvariantCulture, $"0/{ThreadNetworkDiagnostics.Id}/{ThreadNetworkDiagnostics.Attributes.NeighborTable}");

        // Act
        await session.SendAndWaitAsync("attribute_updated", new JsonArray(5, path, new JsonArray(CreateNeighborJson(averageRssi: -58, lastRssi: -57))));

        // Assert
        Assert.Equal(-58, node.SignalStrength);
        Assert.Equal([-58], changes);
    }

    [Fact]
    public async Task WhenNodeUpdateAddsThreadNetworkDiagnosticsAndNodeDisconnects_ThenSignalStrengthFollows()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(new MatterNodeBuilder(5).Build());
        var node = session.Controller.Nodes[5];
        using var subscription = ObserveSignalStrength(node, out var observed);
        var threadNode = CreateThreadNode(CreateNeighborJson(averageRssi: -62, lastRssi: -63));

        // Act
        await session.SendAndWaitAsync("node_updated", threadNode.Build());
        var afterUpdate = observed.ToArray();
        await session.SendAndWaitAsync("node_updated", threadNode.Unavailable().Build());

        // Assert
        Assert.Equal([-62], afterUpdate);
        Assert.Equal([-62, null], observed);
        Assert.Null(node.SignalStrength);
    }

    private static IDisposable ObserveSignalStrength(MatterNode node, out ConcurrentQueue<int?> observed)
    {
        var changes = new ConcurrentQueue<int?>();
        observed = changes;
        return ((IInterceptorSubject)node).Context.GetPropertyChangeObservable(ImmediateScheduler.Instance)
            .Where(change => ReferenceEquals(change.Property.Subject, node) && change.Property.Name == nameof(MatterNode.SignalStrength))
            .Subscribe(change => changes.Enqueue(change.GetNewValue<int?>()));
    }

    /// <summary>Creates node 5, a Thread end device whose endpoint 0 reports the given neighbor table.</summary>
    private static MatterNodeBuilder CreateThreadNode(params JsonNode[] neighbors) => new MatterNodeBuilder(5)
        .Attribute(0, Descriptor.Id, Descriptor.Attributes.ServerList, new JsonArray(Descriptor.Id, BasicInformation.Id, ThreadNetworkDiagnostics.Id))
        .Attribute(0, ThreadNetworkDiagnostics.Id, ThreadNetworkDiagnostics.Attributes.NeighborTable, new JsonArray(neighbors));

    /// <summary>Creates a neighbor that is not a child, as matterjs-server sends it: a struct keyed by field ID.</summary>
    private static JsonObject CreateNeighborJson(int averageRssi, int lastRssi) => new()
    {
        ["0"] = 0x0102030405060708,
        ["1"] = 10,
        ["2"] = 0x1000,
        ["3"] = 1,
        ["4"] = 1,
        ["5"] = 3,
        ["6"] = averageRssi,
        ["7"] = lastRssi,
        ["8"] = 0,
        ["9"] = 0,
        ["10"] = true,
        ["11"] = true,
        ["12"] = true,
        ["13"] = false
    };
}
