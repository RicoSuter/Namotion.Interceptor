using System.Collections.Concurrent;
using System.Globalization;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using System.Text.Json.Nodes;
using Namotion.Devices.Matter.Devices;
using Namotion.Interceptor;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Change;
using Namotion.Matter.Clusters;
using Namotion.Matter.Testing;

namespace Namotion.Devices.Matter.Tests;

public class MatterSignalStrengthTests
{
    [Fact]
    public void WhenEndDeviceReportsItsParent_ThenSignalStrengthIsTheParentsAverageRssi()
    {
        // Arrange
        var neighbors = new[] { CreateNeighbor(averageRssi: -70, lastRssi: null) };

        // Act
        var signalStrength = MatterConversions.ToSignalStrength(neighbors);

        // Assert
        Assert.Equal(-70, signalStrength);
    }

    [Fact]
    public void WhenRouterReportsRoutersAndChildren_ThenSignalStrengthIsTheStrongestRouter()
    {
        // Arrange
        var neighbors = new[]
        {
            CreateNeighbor(averageRssi: -80, lastRssi: -81),
            CreateNeighbor(averageRssi: -40, lastRssi: -41, isChild: true),
            CreateNeighbor(averageRssi: -65, lastRssi: -66),
            CreateNeighbor(averageRssi: -72, lastRssi: -70)
        };

        // Act
        var signalStrength = MatterConversions.ToSignalStrength(neighbors);

        // Assert
        Assert.Equal(-65, signalStrength);
    }

    [Fact]
    public void WhenAverageRssiIsNotReported_ThenLastRssiIsUsed()
    {
        // Arrange
        var neighbors = new[] { CreateNeighbor(averageRssi: null, lastRssi: -71) };

        // Act
        var signalStrength = MatterConversions.ToSignalStrength(neighbors);

        // Assert
        Assert.Equal(-71, signalStrength);
    }

    [Theory]
    [InlineData(127, 127, null)]
    [InlineData(127, -71, -71)]
    [InlineData(-71, 127, -71)]
    [InlineData(null, 127, null)]
    public void WhenRssiIsTheInvalidMarker_ThenItCountsAsNotReported(int? averageRssi, int? lastRssi, int? expected)
    {
        // Arrange
        var neighbors = new[] { CreateNeighbor((sbyte?)averageRssi, (sbyte?)lastRssi) };

        // Act
        var signalStrength = MatterConversions.ToSignalStrength(neighbors);

        // Assert
        Assert.Equal(expected, signalStrength);
    }

    [Fact]
    public void WhenNeighborTableListsOnlyChildren_ThenSignalStrengthIsNull()
    {
        // Arrange
        var neighbors = new[]
        {
            CreateNeighbor(averageRssi: -55, lastRssi: -56, isChild: true),
            CreateNeighbor(averageRssi: -68, lastRssi: -67, isChild: true)
        };

        // Act
        var signalStrength = MatterConversions.ToSignalStrength(neighbors);

        // Assert
        Assert.Null(signalStrength);
    }

    [Fact]
    public void WhenNeighborTableIsEmpty_ThenSignalStrengthIsNull()
    {
        // Act
        var signalStrength = MatterConversions.ToSignalStrength([]);

        // Assert
        Assert.Null(signalStrength);
    }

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

    private static ThreadNetworkDiagnostics.NeighborTableStruct CreateNeighbor(sbyte? averageRssi, sbyte? lastRssi, bool isChild = false) => new()
    {
        ExtAddress = 0x0102030405060708,
        Age = TimeSpan.FromSeconds(10),
        Rloc16 = 0x1000,
        LinkFrameCounter = 1,
        MleFrameCounter = 1,
        Lqi = 3,
        AverageRssi = averageRssi,
        LastRssi = lastRssi,
        FrameErrorRate = 0,
        MessageErrorRate = 0,
        RxOnWhenIdle = true,
        FullThreadDevice = true,
        FullNetworkData = true,
        IsChild = isChild
    };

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
