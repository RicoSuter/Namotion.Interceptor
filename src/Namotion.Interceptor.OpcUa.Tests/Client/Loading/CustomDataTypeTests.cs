using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor.OpcUa.Client;
using Namotion.Interceptor.OpcUa.Client.Loading;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Testing;
using Opc.Ua;
using Opc.Ua.Client;

namespace Namotion.Interceptor.OpcUa.Tests.Client.Loading;

/// <summary>
/// Variables whose DataType is not a built-in type, so its supertypes decide the type. The session is a real one,
/// because its node cache hides a failed request.
/// </summary>
public class CustomDataTypeTests : OpcUaSubjectLoaderTestsBase
{
    private static readonly NodeId RootId = new(1, 2);
    private static readonly NodeId PlainId = new(2, 2);
    private static readonly NodeId CustomId = new(3, 2);
    private static readonly NodeId OtherCustomId = new(4, 2);
    private static readonly NodeId StateTypeId = new(100, 2);
    private static readonly NodeId BaseStateTypeId = new(101, 2);
    private static readonly NodeId SpeedTypeId = new(102, 2);
    private static readonly NodeId OtherStateTypeId = new(103, 2);

    private readonly Dictionary<NodeId, NodeId> _dataTypes = new()
    {
        [PlainId] = DataTypeIds.String,
        [CustomId] = StateTypeId
    };

    private readonly Dictionary<NodeId, NodeId> _superTypes = new()
    {
        [StateTypeId] = BaseStateTypeId,
        [OtherStateTypeId] = BaseStateTypeId,
        [BaseStateTypeId] = DataTypeIds.Enumeration,
        [SpeedTypeId] = DataTypeIds.Double
    };

    private readonly FakeServerChannel _channel;
    private readonly Session _session;

    public CustomDataTypeTests()
    {
        _channel = new FakeServerChannel(BaseConfiguration.ResolvedTelemetryContext) { Browse = Browse, Read = Read };
        _session = _channel.CreateSession();
    }

    [Theory]
    [InlineData(StatusCodes.BadNotConnected, false)]
    [InlineData(StatusCodes.BadSecureChannelClosed, false)]
    [InlineData(StatusCodes.BadRequestTimeout, false)]
    [InlineData(StatusCodes.BadNotConnected, true)]
    public async Task WhenTheConnectionIsLostDuringTheLookupOfADataType_ThenTheLoadFailsWithoutACommit(uint statusCode, bool isLostAtTheSuperType)
    {
        // Arrange
        var typeId = isLostAtTheSuperType ? BaseStateTypeId : StateTypeId;
        _channel.BeforeResponseAsync = request => GetNodeIds(request).Contains(typeId)
            ? Task.FromException(new ServiceResultException(statusCode))
            : Task.CompletedTask;
        var (loader, ownership, subject) = CreateLoader((_, _) => Task.FromResult(true));

        // Act
        var exception = await Assert.ThrowsAsync<ServiceResultException>(() => LoadAsync(loader, subject));

        // Assert
        Assert.Equal(statusCode, exception.StatusCode);
        Assert.Equal(0, ownership.Count);
    }

    [Fact]
    public async Task WhenOnlyTheReferencesOfADataTypeCannotBeFetched_ThenTheLoadFailsWithoutACommit()
    {
        // Arrange
        _channel.BeforeResponseAsync = request => request is BrowseRequest && GetNodeIds(request).Contains(StateTypeId)
            ? Task.FromException(new ServiceResultException(StatusCodes.BadNotConnected))
            : Task.CompletedTask;
        var (loader, ownership, subject) = CreateLoader((_, _) => Task.FromResult(true));

        // Act & Assert
        await Assert.ThrowsAsync<ServiceResultException>(() => LoadAsync(loader, subject));
        Assert.Equal(0, ownership.Count);
    }

    [Fact]
    public async Task WhenTheBrowseOfADataTypeReturnsAStatusAboutTheServer_ThenTheLoadFailsWithoutACommit()
    {
        // Arrange
        _channel.BrowseStatus = nodeId => nodeId == StateTypeId ? StatusCodes.BadServerHalted : StatusCodes.Good;
        var (loader, ownership, subject) = CreateLoader((_, _) => Task.FromResult(true));

        // Act & Assert
        var exception = await Assert.ThrowsAsync<OpcUaTransientServiceException>(() => LoadAsync(loader, subject));
        Assert.Equal(StateTypeId, exception.NodeId);
        Assert.Equal(0, ownership.Count);
    }

    [Fact]
    public async Task WhenVariablesHaveCustomDataTypes_ThenEachTypeIsLookedUpOnceInOneCallPerLevel()
    {
        // Arrange
        _dataTypes[OtherCustomId] = SpeedTypeId;
        _dataTypes[new NodeId(5, 2)] = StateTypeId;
        _dataTypes[new NodeId(6, 2)] = OtherStateTypeId;
        var typeLookups = new List<NodeId[]>();
        _channel.BeforeResponseAsync = request =>
        {
            if (GetNodeIds(request).Intersect(_superTypes.Keys).Any())
            {
                typeLookups.Add(GetNodeIds(request));
            }
            return Task.CompletedTask;
        };
        var (loader, _, subject) = CreateLoader((_, _) => Task.FromResult(true));

        // Act
        var monitoredItems = await LoadAsync(loader, subject);

        // Assert
        Assert.Equal(5, monitoredItems.Count);
        Assert.Equal(typeof(string), GetPropertyType(subject, PlainId));
        Assert.Equal(typeof(int), GetPropertyType(subject, CustomId));
        Assert.Equal(typeof(double), GetPropertyType(subject, OtherCustomId));
        Assert.Equal(2, typeLookups.Count);
        Assert.Equal(new HashSet<NodeId> { StateTypeId, OtherStateTypeId, SpeedTypeId }, typeLookups[0].ToHashSet());
        Assert.Equal(3, typeLookups[0].Length);
        Assert.Equal([BaseStateTypeId], typeLookups[1]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenTheServerRejectsABatchOfDataTypes_ThenTheyAreResolvedInSmallerOnes(bool isWholeBatchRejected)
    {
        // Arrange: the server rejects the request, or it has no continuation points for the nodes in it.
        _dataTypes[OtherCustomId] = SpeedTypeId;
        var typeLookups = new List<IServiceRequest>();
        var batchSize = 0;
        _channel.BeforeResponseAsync = request =>
        {
            batchSize = GetNodeIds(request).Intersect(_superTypes.Keys).Count();
            if (batchSize > 0)
            {
                typeLookups.Add(request);
            }
            return batchSize > 1 && isWholeBatchRejected
                ? Task.FromException(new ServiceResultException(StatusCodes.BadTooManyOperations))
                : Task.CompletedTask;
        };
        _channel.BrowseStatus = _ => batchSize > 1 ? StatusCodes.BadNoContinuationPoints : StatusCodes.Good;
        var (loader, _, subject) = CreateLoader((_, _) => Task.FromResult(true));

        // Act
        await LoadAsync(loader, subject);

        // Assert: the node cache of the session would resolve them as well, but not with a browse of the supertypes.
        Assert.Equal(typeof(int), GetPropertyType(subject, CustomId));
        Assert.Equal(typeof(double), GetPropertyType(subject, OtherCustomId));
        Assert.Equal([2, 1, 1, 1], typeLookups.Select(request => GetNodeIds(request).Length));
        Assert.All(typeLookups, request => Assert.All(
            Assert.IsType<BrowseRequest>(request).NodesToBrowse, node => Assert.Equal(BrowseDirection.Inverse, node.BrowseDirection)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenTheServerCannotTellTheBuiltInTypeOfADataType_ThenOnlyItsVariableIsSkipped(bool isKnown)
    {
        // Arrange: a type that the server does not know, or one without a supertype.
        _superTypes.Remove(StateTypeId);
        _channel.BrowseStatus = nodeId => nodeId == StateTypeId && !isKnown ? StatusCodes.BadNodeIdUnknown : StatusCodes.Good;
        var (loader, _, subject) = CreateLoader((_, _) => Task.FromResult(true));

        // Act
        var monitoredItems = await LoadAsync(loader, subject);

        // Assert
        Assert.Equal([PlainId], monitoredItems.Select(item => item.StartNodeId));
    }

    [Fact]
    public async Task WhenTheSuperTypesFormACycle_ThenOnlyTheVariableIsSkipped()
    {
        // Arrange
        _superTypes[BaseStateTypeId] = StateTypeId;
        var (loader, _, subject) = CreateLoader((_, _) => Task.FromResult(true));

        // Act: the channel completes synchronously, so an endless walk would never return to a wait on this thread.
        var monitoredItems = await DedicatedThreadTestHelpers
            .RunOnDedicatedThreadAsync(() => LoadAsync(loader, subject)).Unwrap().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal([PlainId], monitoredItems.Select(item => item.StartNodeId));
    }

    [Fact]
    public async Task WhenAnOverridePassesAnotherDataTypeToTheBase_ThenItIsResolved()
    {
        // Arrange
        var (loader, _, subject) = CreateLoader((_, _) => Task.FromResult(true), typeResolver: new SpeedTypeResolver());

        // Act
        await LoadAsync(loader, subject);

        // Assert
        Assert.Equal(typeof(double), GetPropertyType(subject, PlainId));
    }

    [Fact]
    public async Task WhenOnlyTheClientKnowsADataType_ThenItIsResolved()
    {
        // Arrange: the application has loaded the standard types into the node cache of the session.
        _session.NodeCache.LoadUaDefinedTypes(_session.SystemContext);
        _dataTypes[CustomId] = DataTypeIds.Range;
        _channel.BrowseStatus = nodeId => nodeId == DataTypeIds.Range ? StatusCodes.BadNodeIdUnknown : StatusCodes.Good;
        var (loader, _, subject) = CreateLoader((_, _) => Task.FromResult(true));

        // Act
        await LoadAsync(loader, subject);

        // Assert
        Assert.Equal(typeof(ExtensionObject), GetPropertyType(subject, CustomId));
    }

    private Task<IReadOnlyList<MonitoredItem>> LoadAsync(OpcUaSubjectLoader loader, IInterceptorSubject subject) =>
        loader.LoadSubjectAsync(subject, CreateObjectReferenceDescription("Root", RootId), _session, CancellationToken.None);

    private static Type? GetPropertyType(IInterceptorSubject subject, NodeId nodeId) =>
        subject.TryGetRegisteredSubject()!.TryGetProperty($"Variable{nodeId.Identifier}")?.Type;

    private static NodeId[] GetNodeIds(IServiceRequest request) => request switch
    {
        BrowseRequest browse => [.. browse.NodesToBrowse.Select(node => node.NodeId)],
        ReadRequest read => [.. read.NodesToRead.Select(node => node.NodeId).Distinct()],
        _ => []
    };

    private ReferenceDescriptionCollection Browse(NodeId nodeId)
    {
        if (nodeId == RootId)
        {
            return [.. _dataTypes.Keys.Select(id => CreateTestReferenceDescription($"Variable{id.Identifier}", id))];
        }

        return _superTypes.TryGetValue(nodeId, out var superTypeId)
            ?
            [
                new ReferenceDescription
                {
                    NodeId = superTypeId,
                    ReferenceTypeId = ReferenceTypeIds.HasSubtype,
                    IsForward = false,
                    BrowseName = new QualifiedName("SuperType"),
                    NodeClass = NodeClass.DataType
                }
            ]
            : [];
    }

    private DataValue Read(ReadValueId value) => (value.AttributeId, _dataTypes.TryGetValue(value.NodeId, out var dataTypeId)) switch
    {
        (Opc.Ua.Attributes.DataType, true) => new DataValue(new Variant(dataTypeId)),
        (Opc.Ua.Attributes.ValueRank, true) => new DataValue(new Variant(-1)),
        (Opc.Ua.Attributes.NodeId, false) => new DataValue(new Variant(value.NodeId)),
        (Opc.Ua.Attributes.NodeClass, false) => new DataValue(new Variant((int)NodeClass.DataType)),
        (Opc.Ua.Attributes.BrowseName, false) => new DataValue(new Variant(new QualifiedName("Type"))),
        (Opc.Ua.Attributes.DisplayName, false) => new DataValue(new Variant(new LocalizedText("Type"))),
        (Opc.Ua.Attributes.IsAbstract, false) => new DataValue(new Variant(false)),
        _ => new DataValue(StatusCodes.BadAttributeIdInvalid)
    };

    private sealed class SpeedTypeResolver() : OpcUaTypeResolver(NullLogger<OpcUaTypeResolver>.Instance)
    {
        protected override Task<Type?> ResolveVariableNodeTypeAsync(OpcUaVariableNodeContext node, CancellationToken cancellationToken) =>
            base.ResolveVariableNodeTypeAsync(node with { DataType = new DataValue(new Variant(SpeedTypeId)) }, cancellationToken);
    }
}
