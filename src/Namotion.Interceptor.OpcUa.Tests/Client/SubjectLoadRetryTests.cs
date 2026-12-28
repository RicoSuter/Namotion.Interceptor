using Moq;
using Namotion.Interceptor.OpcUa.Client;
using Namotion.Interceptor.OpcUa.Tests.Integration.Testing;
using Namotion.Interceptor.Registry.Abstractions;
using Opc.Ua;
using Opc.Ua.Client;
using static Namotion.Interceptor.OpcUa.Tests.Client.ClientSourceTestFactory;

namespace Namotion.Interceptor.OpcUa.Tests.Client;

public class SubjectLoadRetryTests
{
    private static readonly NodeId MachineNodeId = new("Machine", 2);

    [Fact]
    public async Task WhenTheServerHasNoRootNode_ThenTheLoadIsRetriedWithAGrowingGap()
    {
        // Arrange
        var server = new FakeServer();
        await using var source = CreateClientSource(configuration: CreateRootPathConfiguration());
        var browsedChecks = new List<int>();

        // Act
        for (var check = 1; check <= 20; check++)
        {
            var browseCount = server.RootBrowseCount;
            var monitoredItems = await source.TryLoadSubjectIfDueAsync(server.Session.Object, CancellationToken.None);
            if (server.RootBrowseCount > browseCount)
            {
                browsedChecks.Add(check);
                Assert.Empty(monitoredItems!);
            }
        }

        // Assert
        Assert.Equal([1, 2, 4, 8, 16], browsedChecks);
        Assert.False(source.IsSubjectLoaded);
    }

    [Fact]
    public async Task WhenTheRootNodeAppearsLater_ThenTheRetriedLoadMonitorsItsNodes()
    {
        // Arrange
        var server = new FakeServer();
        await using var source = CreateClientSource(configuration: CreateRootPathConfiguration());
        await source.TryLoadSubjectIfDueAsync(server.Session.Object, CancellationToken.None);

        // Act
        server.HasNodes = true;
        var monitoredItems = await source.TryLoadSubjectIfDueAsync(server.Session.Object, CancellationToken.None);

        // Assert
        var monitoredItem = Assert.Single(monitoredItems!);
        Assert.Equal(nameof(TestRoot.Name), ((RegisteredSubjectProperty)monitoredItem.Handle!).Name);
        Assert.True(source.IsSubjectLoaded);
    }

    [Fact]
    public async Task WhenNoLoadFoundTheSubjectYet_ThenANewSessionLoadsItFromTheServer()
    {
        // Arrange
        var server = new FakeServer();
        await using var source = CreateClientSource(configuration: CreateRootPathConfiguration());
        await source.LoadSubjectFromServerAsync(server.Session.Object, CancellationToken.None);

        // Act - well within the backoff of the health loop's retries.
        server.HasNodes = true;
        var monitoredItems = await source.CreateMonitoredItemsForSessionAsync(server.Session.Object, CancellationToken.None);

        // Assert
        Assert.Single(monitoredItems);
        Assert.True(source.IsSubjectLoaded);
    }

    [Fact]
    public async Task WhenTheSubjectIsLoaded_ThenANewSessionRecreatesItsItemsWithoutBrowsing()
    {
        // Arrange
        var server = new FakeServer { HasNodes = true };
        await using var source = CreateClientSource(configuration: CreateRootPathConfiguration());
        await source.LoadSubjectFromServerAsync(server.Session.Object, CancellationToken.None);
        var browseCount = server.RootBrowseCount;

        // Act
        var monitoredItems = await source.CreateMonitoredItemsForSessionAsync(server.Session.Object, CancellationToken.None);

        // Assert
        Assert.Single(monitoredItems);
        Assert.Equal(browseCount, server.RootBrowseCount);
    }

    private static OpcUaClientConfiguration CreateRootPathConfiguration()
    {
        var configuration = CreateConfiguration();
        configuration.RootPath = ["Machine"];
        return configuration;
    }

    /// <summary>
    /// A session whose server has the root node Machine with a Name variable once <see cref="HasNodes"/> is set.
    /// </summary>
    private sealed class FakeServer
    {
        private int _rootBrowseCount;

        public FakeServer()
        {
            Session.SetupGet(session => session.NamespaceUris).Returns(new NamespaceTable());
            Session
                .Setup(session => session.BrowseAsync(
                    It.IsAny<RequestHeader>(),
                    It.IsAny<ViewDescription>(),
                    It.IsAny<uint>(),
                    It.IsAny<BrowseDescriptionCollection>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync((RequestHeader _, ViewDescription _, uint _, BrowseDescriptionCollection nodesToBrowse, CancellationToken _) =>
                    new BrowseResponse
                    {
                        Results = [new BrowseResult { References = Browse(nodesToBrowse[0].NodeId) }],
                        DiagnosticInfos = []
                    });
        }

        public Mock<ISession> Session { get; } = new();

        public bool HasNodes { get; set; }

        public int RootBrowseCount => _rootBrowseCount;

        private ReferenceDescriptionCollection Browse(NodeId nodeId)
        {
            var references = new ReferenceDescriptionCollection();
            if (nodeId == ObjectIds.ObjectsFolder)
            {
                _rootBrowseCount++;
                if (HasNodes)
                {
                    references.Add(CreateReference("Machine", MachineNodeId, NodeClass.Object));
                }
            }
            else if (nodeId == MachineNodeId && HasNodes)
            {
                references.Add(CreateReference(nameof(TestRoot.Name), new NodeId("Name", 2), NodeClass.Variable));
            }

            return references;
        }

        private static ReferenceDescription CreateReference(string browseName, NodeId nodeId, NodeClass nodeClass) =>
            new()
            {
                NodeId = new ExpandedNodeId(nodeId),
                BrowseName = new QualifiedName(browseName, 2),
                DisplayName = new LocalizedText(browseName),
                NodeClass = nodeClass
            };
    }
}
