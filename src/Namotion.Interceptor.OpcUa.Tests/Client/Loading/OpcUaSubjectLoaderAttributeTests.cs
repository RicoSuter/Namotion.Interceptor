using Namotion.Interceptor.Registry;
using Namotion.Interceptor.OpcUa.Attributes;
using Opc.Ua;
using Opc.Ua.Client;

namespace Namotion.Interceptor.OpcUa.Tests.Client.Loading;

public class OpcUaSubjectLoaderAttributeTests : OpcUaSubjectLoaderTestsBase
{
    [Theory]
    [InlineData(3)]
    [InlineData(500)]
    public async Task WhenAttributesAreNestedDeeply_ThenEveryLevelIsLoaded(int depth)
    {
        // Arrange: a variable, whose attribute has an attribute, and so on.
        var rootId = new NodeId(1, 0);
        var levelIds = Enumerable.Range(0, depth + 1).Select(level => new NodeId((uint)(8000 + level), 2)).ToList();
        var browseTree = new Dictionary<NodeId, ReferenceDescription[]>
        {
            [rootId] = [CreateTestReferenceDescription("Value", levelIds[0])]
        };
        for (var level = 0; level < depth; level++)
        {
            browseTree[levelIds[level]] = [CreateTestReferenceDescription("A", levelIds[level + 1])];
        }

        var mockSession = CreateMockSession();
        SetupBrowseAsync(mockSession, browseTree);
        SetupReadAsync(mockSession, levelIds.ToDictionary(nodeId => nodeId, _ => (DataTypeIds.Int32, -1)));
        var (loader, _, subject) = CreateLoader(
            shouldAddDynamicProperties: (_, _) => Task.FromResult(true),
            shouldAddDynamicAttributes: (_, _) => Task.FromResult(true));

        // Act
        var monitoredItems = await loader.LoadSubjectAsync(
            subject, CreateTestReferenceDescription("Root", rootId), mockSession.Object, CancellationToken.None);

        // Assert
        Assert.Equal(levelIds, monitoredItems.Select(item => item.StartNodeId));
    }

    [Fact]
    public async Task WhenEveryAttributeLevelRefersToAllNodesOfTheNextOne_ThenEachNodeIsFollowedOnce()
    {
        // Arrange: following every path would double the attributes with each level.
        const int depth = 12;
        var rootId = new NodeId(1, 0);
        var valueId = new NodeId(2, 0);
        ReferenceDescription[] CreateLevel(int level) =>
        [
            CreateTestReferenceDescription("A", new NodeId((uint)(2 * level), 2)),
            CreateTestReferenceDescription("B", new NodeId((uint)(2 * level + 1), 2))
        ];
        var browseTree = new Dictionary<NodeId, ReferenceDescription[]>
        {
            [rootId] = [CreateTestReferenceDescription("Value", valueId)],
            [valueId] = CreateLevel(0)
        };
        for (var level = 0; level < depth - 1; level++)
        {
            browseTree[new NodeId((uint)(2 * level), 2)] = browseTree[new NodeId((uint)(2 * level + 1), 2)] = CreateLevel(level + 1);
        }

        var mockSession = CreateMockSession();
        SetupBrowseAsync(mockSession, browseTree);
        SetupReadAsync(mockSession, Enumerable.Range(0, 2 * depth)
            .Select(id => new NodeId((uint)id, 2)).Append(valueId).ToDictionary(nodeId => nodeId, _ => (DataTypeIds.Int32, -1)));
        var (loader, _, subject) = CreateLoader(
            shouldAddDynamicProperties: (_, _) => Task.FromResult(true),
            shouldAddDynamicAttributes: (_, _) => Task.FromResult(true));

        // Act
        var monitoredItems = await loader.LoadSubjectAsync(
            subject, CreateTestReferenceDescription("Root", rootId), mockSession.Object, CancellationToken.None);

        // Assert: the value, two attributes of it, and two below each of the two nodes of every other level.
        Assert.Equal(1 + 2 + 4 * (depth - 1), monitoredItems.Count);
        Assert.Equal(1 + 2 * depth, monitoredItems.Select(item => item.StartNodeId).Distinct().Count());
    }

    [Fact]
    public async Task WhenAttributeAlreadyRegisteredByExternalSource_ThenDynamicAttributeIsSkippedWithoutCrash()
    {
        // Arrange: simulate the ServerStatus@State duplicate-key crash. A lifecycle handler from
        // another source registers a registry attribute (here: "State") on a property *before*
        // the OPC UA loader browses the server. The browse then returns a same-named dynamic
        // Variable child, which the loader's second pass would normally try to AddAttribute,
        // throwing "duplicate key". The safety net in LoadAttributesAsync should detect the
        // existing registration via TryGetAttribute and skip with a warning instead.
        var statusNodeId = new NodeId(7001, 2);
        var stateNodeId = new NodeId(7002, 2);

        var mockSession = CreateMockSession();
        SetupBrowseAsync(mockSession, new Dictionary<NodeId, ReferenceDescription[]>
        {
            [new NodeId(1, 0)] =
            [
                CreateTestReferenceDescription("ServerStatus", new ExpandedNodeId(statusNodeId))
            ],
            [statusNodeId] =
            [
                CreateTestReferenceDescription("State", new ExpandedNodeId(stateNodeId))
            ]
        });

        var (loader, _, subject) = CreateLoader(shouldAddDynamicAttributes: (_, _) => Task.FromResult(true));

        var registeredSubject = subject.TryGetRegisteredSubject()!;

        var serverStatus = registeredSubject.AddProperty(
            "ServerStatus",
            typeof(int),
            _ => 0,
            (_, _) => { },
            new OpcUaNodeAttribute("ServerStatus", "urn:test", "opc")
            {
                NodeIdentifier = "7001",
                NodeNamespaceUri = "urn:test"
            });

        // Pre-register a "State" attribute via a path other than OPC UA browse (no OpcUaNode-
        // Attribute) so the loader's pass 1 cannot match it via the Mapper.
        object? stateValue = null;
        var preRegisteredState = serverStatus.AddAttribute(
            "State",
            typeof(string),
            _ => stateValue,
            (_, o) => stateValue = o);

        var rootNode = CreateTestReferenceDescription("Root", new NodeId(1, 0));

        // Act: must not throw "duplicate key".
        await loader.LoadSubjectAsync(subject, rootNode, mockSession.Object, CancellationToken.None);

        // Assert: the pre-registered attribute survives unchanged (same reference).
        // Identity check, not just existence: discriminates the safety-net path from a hypo-
        // thetical future "make AddAttribute idempotent by replacing" regression that would
        // also not crash but would silently overwrite the lifecycle-handler registration.
        var stateAfterLoad = serverStatus.TryGetAttribute("State");
        Assert.Same(preRegisteredState, stateAfterLoad);
    }

    [Fact]
    public async Task WhenAttributeParentNodeIdWasVisitedInEarlierRound_ThenAttributesAreStillLoaded()
    {
        // Arrange: VarA (NodeId 100) and VarB (NodeId 200) are top-level dynamic Variables.
        // VarA has a dynamic attribute "Quality" -> NodeId 999 (a leaf).
        // VarB has a dynamic attribute "Status"  -> NodeId 100 (the SAME NodeId as VarA's parent).
        //
        // LoadAttributesAsync runs in rounds, and a node counts as visited only below the same variable:
        //   Round 1: processes (VarA, 100) and (VarB, 200) and creates VarA.Quality and VarB.Status.
        //   Round 2: processes (VarA.Quality, 999) and (VarB.Status, 100). The second one is new
        //            even though NodeId 100 was browsed in round 1, and the load context's browse
        //            cache serves its children without a second browse, so VarB.Status gets its
        //            own "Quality" sub-attribute. A traversal keyed on NodeIds alone would drop
        //            the entry and its subtree.
        var rootId = new NodeId(1, 0);
        var varAId = new NodeId(100, 2);
        var varBId = new NodeId(200, 2);
        var sharedQualityId = new NodeId(999, 2);

        var browseTree = new Dictionary<NodeId, ReferenceDescription[]>
        {
            [rootId] =
            [
                CreateTestReferenceDescription("VarA", new ExpandedNodeId(varAId)),
                CreateTestReferenceDescription("VarB", new ExpandedNodeId(varBId))
            ],
            [varAId] =
            [
                CreateTestReferenceDescription("Quality", new ExpandedNodeId(sharedQualityId))
            ],
            [varBId] =
            [
                // VarB's "Status" attribute points to the SAME NodeId as VarA itself,
                // creating the cross-round duplicate that the fix must handle.
                CreateTestReferenceDescription("Status", new ExpandedNodeId(varAId))
            ]
            // sharedQualityId is a leaf (no children).
        };

        var mockSession = CreateMockSession();
        SetupBrowseAsync(mockSession, browseTree);
        SetupReadAsync(mockSession, new Dictionary<NodeId, (NodeId, int)>
        {
            [varAId] = (DataTypeIds.Int32, -1),
            [varBId] = (DataTypeIds.Int32, -1),
            [sharedQualityId] = (DataTypeIds.Int32, -1)
        });

        var (loader, _, subject) = CreateLoader(
            shouldAddDynamicProperties: (_, _) => Task.FromResult(true),
            shouldAddDynamicAttributes: (_, _) => Task.FromResult(true));

        var rootNode = CreateTestReferenceDescription("Root", rootId);

        // Act
        await loader.LoadSubjectAsync(subject, rootNode, mockSession.Object, CancellationToken.None);

        // Assert: VarA has a Quality attribute (round 1 -> round 2 along the normal path).
        var registeredSubject = subject.TryGetRegisteredSubject()!;
        var varAProperty = registeredSubject.Properties.Single(p => p.Name == "VarA");
        Assert.NotNull(varAProperty.TryGetAttribute("Quality"));

        // Assert: VarB has a Status attribute, and crucially Status has its own Quality
        // sub-attribute, served from the browse cache for the parent NodeId round 1 browsed.
        var varBProperty = registeredSubject.Properties.Single(p => p.Name == "VarB");
        var statusAttribute = varBProperty.TryGetAttribute("Status");
        Assert.NotNull(statusAttribute);
        Assert.NotNull(statusAttribute.TryGetAttribute("Quality"));
    }

    [Fact]
    public async Task WhenAttributeGraphHasCycle_ThenTraversalTerminatesOnEveryLoad()
    {
        // Arrange: Root -> Value, whose attribute A has the child B, and B's child is A again by
        // NodeId. Following NodeIds alone nests A under B under A without end.
        var valueId = new NodeId(7101, 2);
        var attributeAId = new NodeId(7102, 2);
        var attributeBId = new NodeId(7103, 2);

        var browseTree = new Dictionary<NodeId, ReferenceDescription[]>
        {
            [new NodeId(1, 0)] = [CreateTestReferenceDescription("Value", new ExpandedNodeId(valueId))],
            [valueId] = [CreateTestReferenceDescription("A", new ExpandedNodeId(attributeAId))],
            [attributeAId] = [CreateTestReferenceDescription("B", new ExpandedNodeId(attributeBId))],
            [attributeBId] = [CreateTestReferenceDescription("A", new ExpandedNodeId(attributeAId))]
        };

        var mockSession = CreateMockSession();
        SetupBrowseAsync(mockSession, browseTree);
        SetupReadAsync(mockSession, new Dictionary<NodeId, (NodeId, int)>
        {
            [valueId] = (DataTypeIds.Int32, -1),
            [attributeAId] = (DataTypeIds.Int32, -1),
            [attributeBId] = (DataTypeIds.Int32, -1)
        });

        var (loader, _, subject) = CreateLoader(
            shouldAddDynamicProperties: (_, _) => Task.FromResult(true),
            shouldAddDynamicAttributes: (_, _) => Task.FromResult(true));

        var rootNode = CreateTestReferenceDescription("Root", new NodeId(1, 0));

        // Act
        await loader.LoadSubjectAsync(subject, rootNode, mockSession.Object, CancellationToken.None);

        // Assert: exactly Value.A and Value.A.B exist.
        var registeredSubject = subject.TryGetRegisteredSubject()!;
        var value = registeredSubject.Properties.Single(property => property.Name == "Value");
        var attributeA = Assert.Single(value.Attributes);
        var attributeB = Assert.Single(attributeA.Attributes);
        Assert.Empty(attributeB.Attributes);
        Assert.Equal(2, registeredSubject.Properties.Count(property => property.IsAttribute));

        // Root, then one attribute round each for Value, A and B; B's child A is skipped as visited.
        var browseCallCount = mockSession.Invocations.Count(invocation => invocation.Method.Name == nameof(ISession.BrowseAsync));
        Assert.Equal(4, browseCallCount);

        // Act: the next load finds the attributes that the first one added.
        var monitoredItems = await loader.LoadSubjectAsync(subject, rootNode, mockSession.Object, CancellationToken.None);

        // Assert
        Assert.Equal([valueId, attributeAId, attributeBId], monitoredItems.Select(item => item.StartNodeId));
        Assert.Equal(2, registeredSubject.Properties.Count(property => property.IsAttribute));
    }
}
