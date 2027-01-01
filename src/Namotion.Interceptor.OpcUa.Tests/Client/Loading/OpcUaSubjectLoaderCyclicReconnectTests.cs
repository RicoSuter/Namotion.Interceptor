using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Interceptors;
using Namotion.Interceptor.OpcUa.Client.Loading;
using Namotion.Interceptor.OpcUa.Tests.Client.Loading.Models;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace Namotion.Interceptor.OpcUa.Tests.Client.Loading;

/// <summary>
/// Repeated loads into the same model after the server changed the references between its nodes, which form cycles.
/// </summary>
public class OpcUaSubjectLoaderCyclicReconnectTests : OpcUaSubjectLoaderTestsBase
{
    [Fact]
    public async Task WhenAReconnectReleasesTheParentThatASharedSubjectInheritsItsContextFrom_ThenItLoadsEveryNode()
    {
        // Arrange
        var nodes = CreateNodes(6);
        var subject = new CyclicSubject(CreateSubjectContext());
        var (loader, _, _) = CreateLoaderFor(subject);
        SetReferencesBefore(nodes);
        await LoadAndAssertAsync(loader, subject, nodes);

        // Act & Assert
        SetReferencesAfter(nodes);
        await LoadAndAssertAsync(loader, subject, nodes);
    }

    [Fact]
    public async Task WhenASubjectOfTheModelInheritsItsContextFromAReleasedParent_ThenTheLoadMonitorsIt()
    {
        // Arrange: the application moves the item from a parent, which only the item referred to, to the root.
        var nodes = CreateNodes(2);
        (nodes[0].First, nodes[1].First) = (nodes[1], nodes[1]);
        var subject = new CyclicSubject(CreateSubjectContext());
        var item = new CyclicSubject();
        item.First = item;
        subject.First = new CyclicSubject { First = item };
        subject.First = item;
        var isRegistered = item.TryGetRegisteredSubject() is not null;
        var (loader, _, _) = CreateLoaderFor(subject);

        // Act & Assert
        await LoadAndAssertAsync(loader, subject, nodes);
        Assert.False(isRegistered);
        Assert.Same(item, subject.First);
    }

    [Fact]
    public async Task WhenBindingsReleaseTheContextsOfSubjects_ThenInterceptorsSeeTheirNextBindings()
    {
        // Arrange: at two depths, so that the commit loses the second item after it linked the first one.
        var nodes = CreateNodes(12);
        var (subject, writeHook) = CreateModel();
        var child = new CyclicSubject();
        subject.Items = [child];
        nodes[0].Items = [nodes[6]];
        var item = AddItemThatLosesItsContext(subject, nodes[..6]);
        var childItem = AddItemThatLosesItsContext(child, nodes[6..]);
        var removedItems = new[] { item.Items![0], childItem.Items![0] };
        var (loader, _, _) = CreateLoaderFor(subject);
        var writtenProperties = new HashSet<PropertyReference>(PropertyReference.Comparer);
        writeHook.AfterWrite = property => writtenProperties.Add(property);

        // Act
        await LoadAndAssertAsync(loader, subject, nodes);

        // Assert
        Assert.Same(item, subject.First);
        Assert.Same(childItem, child.First);
        Assert.Contains(new PropertyReference(item, nameof(CyclicSubject.First)), writtenProperties);
        Assert.Contains(new PropertyReference(childItem, nameof(CyclicSubject.First)), writtenProperties);
        Assert.All(removedItems, removedItem => Assert.Null(removedItem.TryGetRegisteredSubject()));

        static CyclicSubject AddItemThatLosesItsContext(CyclicSubject owner, CyclicNode[] nodes)
        {
            // The item inherits its context from the parent, and from the outside subject once the load gives the
            // parent another child. The load then releases the holder, so that only the outside subject holds itself.
            var item = new CyclicSubject { Items = [new CyclicSubject()] };
            var outside = new CyclicSubject { Second = item };
            outside.First = outside;
            owner.Second = new CyclicSubject
            {
                First = new CyclicSubject { First = item },
                Items = [new CyclicSubject { First = outside }]
            };
            owner.First = item;

            (nodes[0].First, nodes[0].Second) = (nodes[1], nodes[2]);
            nodes[1].First = nodes[3];
            nodes[2].First = nodes[4];
            nodes[4].First = nodes[5];
            return item;
        }
    }

    [Fact]
    public async Task WhenTheRollbackOfACommitReleasesTheContextOfASubject_ThenTheNextLoadLoadsEveryNode()
    {
        // Arrange: the item inherits its context from the parent, and from a new subject that holds itself once the
        // load gives the parent another child. The rollback releases the new subject before it restores the item.
        var item = new CyclicSubject();
        var (subject, writeHook) = CreateModel();
        subject.First = new CyclicSubject { First = item };
        subject.Items = [item]; // Lets the lifecycle find the new subject before the root when it looks for a parent.
        subject.Second = item;
        subject.Items = [];

        var nodes = CreateNodes(7);
        (nodes[0].First, nodes[0].Second, nodes[0].Items) = (nodes[1], nodes[2], [nodes[3]]);
        nodes[1].First = nodes[5];
        nodes[2].First = nodes[6];
        nodes[3].First = nodes[4];
        (nodes[4].First, nodes[4].Second) = (nodes[4], nodes[2]);
        var (loader, _, _) = CreateLoaderFor(subject);
        writeHook.AfterWrite = property =>
        {
            if (property.Subject == subject)
            {
                writeHook.AfterWrite = null;
                throw new InvalidOperationException("The last write of the commit fails.");
            }
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => LoadAsync(loader, subject, nodes));
        Assert.Null(item.First);

        // Act & Assert
        await LoadAndAssertAsync(loader, subject, nodes);
        Assert.Same(item, subject.Second);
    }

    [Fact]
    public async Task WhenTheApplicationTakesASubjectThatHoldsItselfOutOfTheModelDuringALoad_ThenItIsNotMonitored()
    {
        // Arrange: the item inherits its context from the subject in Second, which the server does not have.
        var nodes = CreateNodes(3);
        (nodes[0].First, nodes[1].First) = (nodes[1], nodes[2]);
        var item = new CyclicSubject();
        item.First = item;
        var parent = new CyclicSubject { First = item };
        var subject = new CyclicSubject(CreateSubjectContext()) { Second = new CyclicSubject { First = item } };
        subject.First = parent;
        var (loader, _, source) = CreateLoaderFor(subject);
        var browseTree = CyclicNode.CreateBrowseTree(nodes);
        var mockSession = CreateMockSession();
        SetupBrowseAsync(mockSession, nodeId =>
        {
            if (nodeId == nodes[2].NameNodeId)
            {
                parent.First = null;
                subject.Second = null;
            }
            return CreateBrowseResult(browseTree, nodeId);
        });

        // Act
        var monitoredItems = await loader.LoadSubjectAsync(
            subject, nodes[0].CreateReference("Machine"), mockSession.Object, CancellationToken.None);

        // Assert
        Assert.Null(item.TryGetRegisteredSubject());
        AssertMonitoredAndClaimed(source, monitoredItems, nodes[0].NameNodeId, nodes[1].NameNodeId);
    }

    [Fact]
    public async Task WhenTheApplicationReleasesTheContextOfASubjectWhileTheCommitWritesToARemovedArea_ThenTheLoadStillLinksIt()
    {
        // Arrange: the item inherits its context from the outside subject, which holds itself, once the application
        // removes the holder. It does so while the commit writes to an area that it removed before.
        var removedItem = new CyclicSubject();
        var item = new CyclicSubject { Items = [removedItem] };
        var outside = new CyclicSubject { Second = item };
        outside.First = outside;
        var areaChild = new CyclicSubject();
        var (subject, writeHook) = CreateModel();
        subject.Items = [new CyclicSubject { First = outside }];
        subject.First = item;
        subject.Second = new CyclicSubject { First = areaChild };

        var nodes = CreateNodes(6);
        (nodes[0].First, nodes[0].Second) = (nodes[1], nodes[2]);
        nodes[1].Second = nodes[3];
        nodes[2].First = nodes[4];
        nodes[4].First = nodes[5]; // Without services below the removed area.
        var (loader, _, _) = CreateLoaderFor(subject);
        var writtenProperties = new HashSet<PropertyReference>(PropertyReference.Comparer);
        writeHook.AfterWrite = property => writtenProperties.Add(property);
        areaChild.RunAfterNextWriteToItems(() => subject.Items = []);

        // Act
        await LoadAsync(loader, subject, nodes, () => subject.Second = null);

        // Assert
        Assert.NotNull(item.Second!.TryGetRegisteredSubject());
        Assert.Null(removedItem.TryGetRegisteredSubject());
        Assert.Contains(new PropertyReference(item, nameof(CyclicSubject.Second)), writtenProperties);
    }

    [Fact]
    public async Task WhenABindingAttachesASubjectAgainThatTheApplicationRemovedDuringTheCommit_ThenTheRepeatedLoadLoadsEveryNode()
    {
        // Arrange: the area has two parents. The application removes it from the first one, so the commit writes to
        // the new subject below it without the lifecycle, and then attaches the area again through the second one.
        var nodes = CreateNodes(5);
        var (root, area, parent, child, grandchild) = (nodes[0], nodes[1], nodes[2], nodes[3], nodes[4]);
        (root.First, root.Second) = (area, parent);
        parent.First = area;
        area.First = child;
        child.First = grandchild;
        var (subject, writeHook) = CreateModel();
        var (loader, _, source) = CreateLoaderFor(subject);

        // Twice, because the load after a repeated one has to be repeated again.
        for (var change = 0; change < 2; change++)
        {
            subject.First = new CyclicSubject();
            var parentSubject = subject.Second = new CyclicSubject();
            writeHook.AfterWrite = _ =>
            {
                writeHook.AfterWrite = null;
                subject.First = null;
            };

            // Act
            await Assert.ThrowsAsync<InvalidOperationException>(() => LoadAsync(loader, subject, nodes));

            // Assert: nothing of the load is left, and the next one is complete.
            Assert.Null(subject.First);
            Assert.Null(parentSubject.First);
            Assert.Equal(
                new HashSet<IInterceptorSubject> { subject, parentSubject },
                ((IInterceptorSubject)subject).Context.GetService<ISubjectRegistry>().KnownSubjects.Keys.ToHashSet());
            Assert.All(source.Ownership.Properties, property => Assert.Same(subject, property.Subject));
            await LoadAndAssertAsync(loader, subject, nodes);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAHandlerRemovesASharedSubjectInEveryLoad_ThenTheSecondLoadIsKeptWithAWarning(bool isReplaced)
    {
        // Arrange: the handler takes the shared subject out of the items before the root holds it.
        var nodes = CreateNodes(4);
        var (root, shared, area, child) = (nodes[0], nodes[1], nodes[2], nodes[3]);
        (root.First, root.Second) = (shared, area);
        area.Items = [shared];
        shared.First = child;
        var (subject, writeHook) = CreateModel();
        var logger = new RecordingLogger();
        var (loader, _, _) = CreateLoaderFor(subject, logger: logger);
        var replacement = new CyclicSubject();
        writeHook.AfterWrite = property =>
        {
            if (property is { Name: nameof(CyclicSubject.Items), Subject: CyclicSubject { Items: [var item] } owner } && item != replacement)
            {
                owner.Items = isReplaced ? [replacement] : [];
            }
        };

        // Act
        await Assert.ThrowsAsync<InvalidOperationException>(() => LoadAsync(loader, subject, nodes));
        await LoadAsync(loader, subject, nodes);

        // Assert
        Assert.NotNull(subject.First!.TryGetRegisteredSubject());
        Assert.NotNull(subject.First!.First!.TryGetRegisteredSubject());
        Assert.Single(logger.Warnings, warning => warning.Contains($"s={shared.Id}"));
        writeHook.AfterWrite = null;
        await LoadAndAssertAsync(loader, subject, nodes);
    }

    [Fact]
    public async Task WhenTheParentThatFoundASharedNodeIsRemovedInEveryLoad_ThenTheSecondLoadIsKeptWithAWarning()
    {
        // Arrange: the shared node is found below the area, which the application removes during each load.
        var nodes = CreateNodes(4);
        var (root, area, other, shared) = (nodes[0], nodes[1], nodes[2], nodes[3]);
        (root.First, root.Second) = (area, other);
        (area.First, other.First) = (shared, shared);
        var subject = new CyclicSubject(CreateSubjectContext());
        var otherSubject = subject.Second = new CyclicSubject();
        var logger = new RecordingLogger();
        var (loader, _, _) = CreateLoaderFor(subject, logger: logger);

        // Act
        await Assert.ThrowsAsync<InvalidOperationException>(LoadWithoutAreaAsync);
        await LoadWithoutAreaAsync();

        // Assert
        Assert.NotNull(otherSubject.First!.TryGetRegisteredSubject());
        Assert.Contains(logger.Warnings, warning => warning.Contains($"s={shared.Id}"));
        await LoadAndAssertAsync(loader, subject, nodes);

        Task LoadWithoutAreaAsync()
        {
            subject.First = new CyclicSubject();
            return LoadAsync(loader, subject, nodes, () => subject.First = null);
        }
    }

    [Fact]
    public async Task WhenTheApplicationRemovesAnAreaForAWhileDuringAWriteToItsLastSubject_ThenTheRepeatedLoadLoadsEveryNode()
    {
        // Arrange: the item holds itself, so it stays attached and its children are not read when the area is added
        // again. The application does that at the next write, before the commit writes to the area.
        var nodes = CreateNodes(7);
        var (root, other, area, otherChild, itemNode) = (nodes[0], nodes[1], nodes[2], nodes[3], nodes[4]);
        (root.First, root.Second) = (other, area);
        (other.First, area.First) = (otherChild, itemNode);
        (itemNode.First, itemNode.Second) = (nodes[5], itemNode);
        otherChild.First = nodes[6];
        var (subject, writeHook) = CreateModel();
        var item = new CyclicSubject();
        item.Second = item;
        var areaSubject = subject.Second = new CyclicSubject { First = item };
        var (loader, _, _) = CreateLoaderFor(subject);
        writeHook.BeforeWrite = property =>
        {
            if (property == new PropertyReference(item, nameof(CyclicSubject.First)))
            {
                writeHook.BeforeWrite = null;
                subject.Second = null;
                writeHook.BeforeWrite = _ =>
                {
                    writeHook.BeforeWrite = null;
                    subject.Second = areaSubject;
                };
            }
        };

        // Act
        await Assert.ThrowsAsync<InvalidOperationException>(() => LoadAsync(loader, subject, nodes));

        // Assert
        Assert.Null(item.First);
        await LoadAndAssertAsync(loader, subject, nodes);
        Assert.Same(item, areaSubject.First);
    }

    [Fact]
    public async Task WhenTheApplicationRemovesAnAreaDuringACommitThatThenFails_ThenNothingOfTheNewSubjectsStaysRegistered()
    {
        // Arrange: the commit fails after it bound the grandchild and after the application removed the area.
        var nodes = CreateNodes(4);
        (nodes[0].First, nodes[1].First, nodes[2].First) = (nodes[1], nodes[2], nodes[3]);
        var (subject, writeHook) = CreateModel();
        var area = subject.First = new CyclicSubject();
        var (loader, _, source) = CreateLoaderFor(subject);
        writeHook.AfterWrite = property =>
        {
            if (property.Name == nameof(CyclicSubject.First))
            {
                writeHook.AfterWrite = null;
                subject.First = null;
                throw new InvalidOperationException("The write fails.");
            }
        };

        // Act
        await Assert.ThrowsAsync<InvalidOperationException>(() => LoadAsync(loader, subject, nodes));

        // Assert
        Assert.Null(area.First);
        Assert.Empty(source.Ownership.Properties);
        Assert.Equal([subject], ((IInterceptorSubject)subject).Context.GetService<ISubjectRegistry>().KnownSubjects.Keys);
        await LoadAndAssertAsync(loader, subject, nodes);
    }

    [Fact]
    public async Task WhenOneOfTwoReferencesToANodeChangesItsTarget_ThenTheReconnectLoadsBothNodes()
    {
        // Arrange
        var nodes = CreateNodes(4);
        var (root, first, shared, other) = (nodes[0], nodes[1], nodes[2], nodes[3]);
        (root.First, root.Second) = (first, shared);
        first.First = shared;
        first.Items = [shared];
        var subject = new CyclicSubject(CreateSubjectContext());
        var (loader, _, _) = CreateLoaderFor(subject);
        await LoadAndAssertAsync(loader, subject, nodes);

        // Act
        first.First = other;
        await LoadAndAssertAsync(loader, subject, nodes);

        // Assert
        Assert.NotSame(subject.Second, subject.First!.First);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    public async Task WhenCyclicNodesChangeAtRandomBetweenReconnects_ThenEveryReconnectLoadsEveryNode(int seed)
    {
        // Arrange
        var random = new Random(seed);
        for (var model = 0; model < 200; model++)
        {
            var nodes = CreateNodes(random.Next(3, 9));
            var subject = new CyclicSubject(CreateSubjectContext());
            var (loader, _, _) = CreateLoaderFor(subject);

            for (var connect = 0; connect < 5; connect++)
            {
                // Act & Assert
                ChangeReferences(nodes, random);
                await LoadAndAssertAsync(loader, subject, nodes);
            }
        }
    }

    private static CyclicNode[] CreateNodes(int count) =>
        [new("Machine"), .. Enumerable.Range(0, count - 1).Select(i => new CyclicNode($"N{i}"))];

    private static (CyclicSubject Subject, WriteHook WriteHook) CreateModel()
    {
        var writeHook = new WriteHook();
        var context = CreateSubjectContext();
        context.AddService(writeHook);
        return (new CyclicSubject(context), writeHook);
    }

    private static void SetReferencesBefore(CyclicNode[] nodes)
    {
        var (root, n0, n1, n2, n3, n4) = (nodes[0], nodes[1], nodes[2], nodes[3], nodes[4], nodes[5]);
        (root.Second, root.Items) = (n2, [n3, n1]);
        n2.Items = [n1];
        (n3.First, n3.Items) = (n4, [n1, n2]);
        n4.Items = [n1, n0];
        n0.Items = [n0, n1];
    }

    private static void SetReferencesAfter(CyclicNode[] nodes)
    {
        // The subject of N1 becomes the one of N0. It inherits the context of the root through Items of the root, which
        // releases it and N3. The lifecycle then lets it inherit from the old subject of N0, which only holds itself.
        var (root, n0, n3, n4) = (nodes[0], nodes[1], nodes[4], nodes[5]);
        (root.Second, root.Items) = (n4, []);
        n4.Items = [n0, n3];
        (n0.Second, n0.Items) = (n4, []);
        (n3.First, n3.Items) = (null, [n0, n3]);
    }

    private static void ChangeReferences(CyclicNode[] nodes, Random random)
    {
        foreach (var node in nodes.Where(_ => random.Next(2) == 0))
        {
            // A load leaves a reference without a node as it is, and takes one of two references to the same node.
            node.First = random.Next(3) == 0 ? Next() : node.First;
            node.Second = random.Next(3) == 0 ? Next() : node.Second;
            node.Second = node.Second == node.First ? null : node.Second;
            node.Items = [.. Enumerable.Range(0, random.Next(4)).Select(_ => Next()).Distinct()];
        }

        // Not the root, because a node that refers to it gets a second subject.
        CyclicNode Next() => nodes[random.Next(1, nodes.Length)];
    }

    private static async Task<Dictionary<PropertyReference, Opc.Ua.NodeId>> LoadAsync(
        OpcUaSubjectLoader loader, CyclicSubject subject, CyclicNode[] nodes, Action? whenEverySubjectIsFound = null)
    {
        var browseTree = CyclicNode.CreateBrowseTree(nodes);
        var mockSession = CreateMockSession();
        SetupBrowseAsync(mockSession, nodeId =>
        {
            // The variables are browsed for attributes after the last level.
            if (nodeId == nodes[0].NameNodeId)
            {
                whenEverySubjectIsFound?.Invoke();
            }
            return CreateBrowseResult(browseTree, nodeId);
        });
        var monitoredItems = await loader.LoadSubjectAsync(
            subject, nodes[0].CreateReference("Machine"), mockSession.Object, CancellationToken.None);
        return monitoredItems.ToDictionary(
            item => ((RegisteredSubjectProperty)item.Handle!).Reference, item => item.StartNodeId, PropertyReference.Comparer);
    }

    /// <summary>
    /// Loads the nodes and asserts that the model has their structure and that the variable of each one is monitored.
    /// </summary>
    private static async Task LoadAndAssertAsync(OpcUaSubjectLoader loader, CyclicSubject subject, CyclicNode[] nodes)
    {
        var monitoredNodeIds = await LoadAsync(loader, subject, nodes);

        var visitedNodes = new Dictionary<CyclicSubject, CyclicNode>();
        AssertLoaded(nodes[0], subject);
        Assert.Equal(visitedNodes.Count, monitoredNodeIds.Count);

        void AssertLoaded(CyclicNode? node, CyclicSubject? nodeSubject)
        {
            if (node is null)
            {
                return;
            }

            Assert.NotNull(nodeSubject);
            if (!visitedNodes.TryAdd(nodeSubject, node))
            {
                Assert.Same(visitedNodes[nodeSubject], node);
                return;
            }

            Assert.NotNull(nodeSubject.TryGetRegisteredSubject());
            Assert.Equal(node.NameNodeId, monitoredNodeIds.GetValueOrDefault(new PropertyReference(nodeSubject, nameof(CyclicSubject.Name))));

            AssertLoaded(node.First, nodeSubject.First);
            AssertLoaded(node.Second, nodeSubject.Second);
            Assert.Equal(node.Items.Length, nodeSubject.Items?.Length ?? 0);
            foreach (var (itemNode, itemSubject) in node.Items.Zip(nodeSubject.Items ?? []))
            {
                AssertLoaded(itemNode, itemSubject);
            }
        }
    }

    [RunsBefore(typeof(LifecycleInterceptor))]
    private sealed class WriteHook : IWriteInterceptor
    {
        public Action<PropertyReference>? BeforeWrite { get; set; }

        public Action<PropertyReference>? AfterWrite { get; set; }

        public void WriteProperty<TProperty>(ref PropertyWriteContext<TProperty> context, WriteInterceptionDelegate<TProperty> next)
        {
            BeforeWrite?.Invoke(context.Property);
            next(ref context);
            AfterWrite?.Invoke(context.Property);
        }
    }
}
