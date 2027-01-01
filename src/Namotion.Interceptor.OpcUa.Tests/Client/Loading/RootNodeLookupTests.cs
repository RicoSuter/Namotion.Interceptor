using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Namotion.Interceptor.OpcUa.Client;
using Namotion.Interceptor.OpcUa.Client.Loading;
using Opc.Ua;
using Opc.Ua.Client;
using static Namotion.Interceptor.OpcUa.Tests.Client.ClientSourceTestFactory;

namespace Namotion.Interceptor.OpcUa.Tests.Client.Loading;

public class RootNodeLookupTests
{
    [Theory]
    [InlineData(null, "Objects")]
    [InlineData("Machines", "Machines")]
    [InlineData("Machines/Mill", "Mill")]
    public async Task WhenTheServerHasTheRootPath_ThenItsLastNodeIsTheRoot(string? rootPath, string expectedName)
    {
        // Act
        var root = await GetRootNodeAsync(rootPath);

        // Assert
        Assert.Equal(expectedName, root.BrowseName.Name);
    }

    [Fact]
    public async Task WhenTheNodeIsInANamespaceTheSessionDoesNotKnow_ThenItThrowsSoTheConnectIsRetried()
    {
        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => GetRootNodeAsync("Foreign"));
        Assert.Contains("'Foreign'", exception.Message);
    }

    [Theory]
    [InlineData("Press")]
    [InlineData("Machines/Press")]
    public async Task WhenTheServerDoesNotHaveTheRootPath_ThenItThrowsSoTheConnectIsRetried(string rootPath)
    {
        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => GetRootNodeAsync(rootPath));
        Assert.Contains("'Press'", exception.Message);
        Assert.Contains($"'{rootPath}'", exception.Message);
    }

    /// <summary>
    /// Looks the root up on a server with the path Objects/Machines/Mill, which returns Mill on a second browse page and
    /// next to Machines a node without a browse name and one in an unknown namespace.
    /// </summary>
    private static async Task<ReferenceDescription> GetRootNodeAsync(string? rootPath)
    {
        var foreign = new ReferenceDescription { NodeId = new ExpandedNodeId("Foreign", "urn:unknown"), BrowseName = "Foreign" };
        var session = new Mock<ISession>();
        session.SetupGet(value => value.NamespaceUris).Returns(new NamespaceTable());
        session
            .Setup(value => value.BrowseAsync(
                It.IsAny<RequestHeader>(),
                It.IsAny<ViewDescription>(),
                It.IsAny<uint>(),
                It.IsAny<BrowseDescriptionCollection>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((RequestHeader _, ViewDescription _, uint _, BrowseDescriptionCollection nodes, CancellationToken _) =>
                new BrowseResponse
                {
                    Results =
                    [
                        nodes[0].NodeId == ObjectIds.ObjectsFolder
                            ? new BrowseResult { References = [new ReferenceDescription { NodeId = new NodeId("Unnamed", 0) }, foreign, CreateReference("Machines")] }
                            : new BrowseResult { References = [], ContinuationPoint = [1] }
                    ]
                });
        session
            .Setup(value => value.BrowseNextAsync(
                It.IsAny<RequestHeader>(), It.IsAny<bool>(), It.IsAny<ByteStringCollection>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BrowseNextResponse { Results = [new BrowseResult { References = [CreateReference("Mill")] }] });

        var configuration = CreateConfiguration();
        configuration.RootPath = rootPath?.Split('/');
        await using var source = CreateClientSource(configuration: configuration);
        var loader = new OpcUaSubjectLoader(source.RootSubject, configuration, source, NullLogger.Instance);
        return await loader.GetRootNodeAsync(session.Object, CancellationToken.None);
    }

    private static ReferenceDescription CreateReference(string name) =>
        new() { NodeId = new NodeId(name, 0), BrowseName = name };
}
