using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Connectors;
using Namotion.Interceptor.Dynamic;
using Namotion.Interceptor.Interceptors;
using Namotion.Interceptor.OpcUa.Client;
using Namotion.Interceptor.OpcUa.Client.Connection;
using Namotion.Interceptor.OpcUa.Tests.Integration.Testing;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Attributes;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;
using Opc.Ua;
using Opc.Ua.Client;
using static Namotion.Interceptor.OpcUa.Tests.Client.ClientSourceTestFactory;

namespace Namotion.Interceptor.OpcUa.Tests.Client.Loading;

/// <summary>
/// Subjects that are detached while the client loads them. The server has one person with an address below People.
/// </summary>
public class SubjectDetachDuringLoadTests
{
    private const string FirstNameNode = "Person.FirstName";
    private const string NicknameNode = "Person.Nickname";
    private const string AddressNode = "Person.Address";
    private const string CityNode = "Person.Address.City";

    [Fact]
    public async Task WhenAnotherThreadDetachesASubjectDuringALoad_ThenNeitherWaitsForTheOther()
    {
        // Arrange
        await using var client = new ConnectedClient();
        var hold = client.HoldBrowse("People");
        var load = client.LoadAsync();
        await hold.Reached.WaitAsync(TestTimeouts.Default);

        // Act: the load is held until the detach returned, which it needs the lifecycle lock for to assign People.
        await Task.Run(() => client.Root.Sensor = null).WaitAsync(TestTimeouts.Default);
        hold.Release();
        await load.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Single(client.Root.People);
        Assert.Equal(3, client.SessionManager.SubscriptionManager.MonitoredItemCount);
    }

    [Fact]
    public async Task WhenALoadShrinksACollection_ThenItDoesNotWaitForItsOwnDetach()
    {
        // Arrange
        await using var client = new ConnectedClient();
        var person = new TestPerson();
        client.Root.People = [person, new TestPerson()];

        // Act
        await client.LoadAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Same(person, Assert.Single(client.Root.People));
        Assert.Equal(3, client.SessionManager.SubscriptionManager.MonitoredItemCount);
    }

    [Theory]
    [InlineData(AddressNode, false)]
    [InlineData(null, false)]
    [InlineData(null, true)]
    public async Task WhenASubjectIsDetachedDuringALoad_ThenNothingOfItStaysClaimedOrMonitoredOrPolled(
        string? heldBrowse, bool isPolled)
    {
        // Arrange: held in a browse nothing is claimed yet, held in the creation of the subscription everything is
        // claimed but nothing is tracked yet.
        await using var client = new ConnectedClient();
        client.Channel.MonitoredItemStatus = isPolled ? StatusCodes.BadNotSupported : StatusCodes.Good;
        client.Root.People = [new TestPerson { Address = null }]; // The load creates the address.
        var hold = heldBrowse is not null
            ? client.HoldBrowse(heldBrowse)
            : client.Hold(request => request is CreateSubscriptionRequest);
        var load = client.LoadAsync();
        await hold.Reached.WaitAsync(TestTimeouts.Default);

        // Act
        await Task.Run(() => client.Root.People = []).WaitAsync(TestTimeouts.Default);
        hold.Release();
        await load.WaitAsync(TestTimeouts.Default);

        // Assert
        var readAfterWriteManager = client.SessionManager.ReadAfterWriteManager!;
        foreach (var node in new[] { FirstNameNode, NicknameNode, CityNode })
        {
            readAfterWriteManager.OnPropertyWritten(new NodeId(node, 2));
        }

        Assert.Empty(client.Root.People);
        Assert.Equal(0, client.Source.Ownership.Count);
        Assert.Equal(0, client.SessionManager.SubscriptionManager.MonitoredItemCount);
        Assert.Equal(0, client.SessionManager.PollingManager!.PollingItemCount);
        Assert.Equal(0, readAfterWriteManager.PendingReadCount);
    }

    [Fact]
    public async Task WhenASubjectIsDetachedAndAttachedAgainDuringALoad_ThenItIsMonitored()
    {
        // Arrange
        await using var client = new ConnectedClient();
        var person = new TestPerson();
        var address = person.Address;
        client.Root.People = [person];
        var hold = client.HoldBrowse("Person");
        var load = client.LoadAsync();
        await hold.Reached.WaitAsync(TestTimeouts.Default);

        // Act
        await Task.Run(() =>
        {
            client.Root.People = [];
            client.Root.People = [person];
        }).WaitAsync(TestTimeouts.Default);
        hold.Release();
        await load.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Same(address, person.Address);
        Assert.Equal(
            [new(person, "FirstName"), new(person, "Nickname"), new(address!, "City")],
            client.Source.Ownership.Properties);
        Assert.Equal(3, client.SessionManager.SubscriptionManager.MonitoredItemCount);
    }

    [Fact]
    public async Task WhenASubjectIsDetachedAndAttachedAgainAfterItsChildrenWereMatched_ThenItsReferenceIsReused()
    {
        // Arrange: held while the type of Nickname is read, which is after the load read the registration of the person.
        await using var client = new ConnectedClient();
        var person = new TestPerson();
        var address = person.Address;
        client.Root.People = [person];
        client.TypeResolver.BeforeResolve = () =>
        {
            client.Root.People = [];
            client.Root.People = [person];
        };

        // Act
        await client.LoadAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Same(address, person.Address);
        Assert.Equal(
            [new(person, "FirstName"), new(person, "Nickname"), new(address!, "City")],
            client.Source.Ownership.Properties);
    }

    [Fact]
    public async Task WhenASubjectIsDetachedAndAttachedAgainAfterItsChildrenWereMatched_ThenTheItemsOfItsCollectionAreReused()
    {
        // Arrange: held while the collection is browsed, which is after the load read the registration of the machine.
        var graph = new PersonInGraph();
        await using var client = new ConnectedClient(graph.Machine);
        var hold = client.HoldBrowse("People");
        var load = client.LoadAsync();
        await hold.Reached.WaitAsync(TestTimeouts.Default);

        // Act
        await Task.Run(() =>
        {
            graph.DetachAncestor();
            graph.AttachAncestor();
        }).WaitAsync(TestTimeouts.Default);
        hold.Release();
        await load.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Same(graph.Person, Assert.Single(graph.Machine.People));
        Assert.Contains(new PropertyReference(graph.Person, "FirstName"), client.Source.Ownership.Properties);
    }

    [Fact]
    public async Task WhenAParentIsDetachedWhileItsNewChildIsCreated_ThenItsNextAttachRegistersTheWholeChild()
    {
        // Arrange: the new person has an address of its own and never becomes attached during the load.
        var graph = new PersonInGraph();
        graph.DetachPerson();
        await using var client = new ConnectedClient(graph.Top, []);
        client.SubjectFactory.BeforeCreate = graph.DetachAncestor;
        await client.LoadAsync().WaitAsync(TestTimeouts.Default);
        var person = Assert.Single(graph.Machine.People);

        // Act
        graph.AttachAncestor();

        // Assert
        Assert.NotNull(person.TryGetRegisteredSubject());
        Assert.NotNull(person.Address!.TryGetRegisteredSubject());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTheApplicationReplacesACollectionDuringALoad_ThenItsCollectionIsKept(bool hasOther)
    {
        // Arrange: the load has already built the new collection from the person when the application removes it.
        await using var client = new ConnectedClient();
        var person = new TestPerson();
        TestPerson[] replacement = hasOther ? [new TestPerson()] : [];
        client.Root.People = [person];
        var hold = client.HoldBrowse("Person");
        var load = client.LoadAsync();
        await hold.Reached.WaitAsync(TestTimeouts.Default);

        // Act
        await Task.Run(() => client.Root.People = replacement).WaitAsync(TestTimeouts.Default);
        hold.Release();
        await load.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Same(replacement, client.Root.People);
        Assert.Null(person.TryGetRegisteredSubject());
        Assert.Equal(0, client.Source.Ownership.Count);
        Assert.Equal(0, client.SessionManager.SubscriptionManager.MonitoredItemCount);
    }

    [Theory]
    [InlineData(AddressNode)]
    [InlineData(CityNode)]
    public async Task WhenTheApplicationSetsAReferenceDuringALoad_ThenItsSubjectIsKeptAndTheLoadedOneIsNotMonitored(string heldBrowse)
    {
        // Arrange
        await using var client = new ConnectedClient();
        var person = new TestPerson { Address = null }; // The load creates the address.
        var address = new TestAddress();
        client.Root.People = [person];
        var hold = client.HoldBrowse(heldBrowse);
        var load = client.LoadAsync();
        await hold.Reached.WaitAsync(TestTimeouts.Default);

        // Act
        await Task.Run(() => person.Address = address).WaitAsync(TestTimeouts.Default);
        hold.Release();
        await load.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Same(address, person.Address);
        Assert.Equal([new(person, "FirstName"), new(person, "Nickname")], client.Source.Ownership.Properties);
        Assert.Same(address, Assert.Single(client.Source.RootSubject.Context.TryGetService<ISubjectRegistry>()!.KnownSubjects.Keys.OfType<TestAddress>()));
        Assert.Equal(
            [FirstNameNode, NicknameNode],
            client.SessionManager.CurrentSession!.Subscriptions
                .SelectMany(subscription => subscription.MonitoredItems)
                .Select(item => (string)item.StartNodeId.Identifier)
                .Order());

        // Act: the next load finds the subject of the application in the model.
        await client.LoadAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Contains(new PropertyReference(address, "City"), client.Source.Ownership.Properties);
    }

    [Fact]
    public async Task WhenTheSubjectOfTheClientItselfIsDetachedWhileSubscribing_ThenNothingStaysMonitored()
    {
        // Arrange: the person inherits its context, so it has no lifecycle once it is detached.
        var parent = new TestRoot(InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry().WithLifecycle());
        var person = new TestPerson();
        parent.People = [person];
        await using var client = new ConnectedClient(person, ["Machine", "People", "People[0]"]);
        var hold = client.Hold(request => request is CreateSubscriptionRequest);
        var load = client.LoadAsync();
        await hold.Reached.WaitAsync(TestTimeouts.Default);

        // Act
        await Task.Run(() => parent.People = []).WaitAsync(TestTimeouts.Default);
        hold.Release();
        await load.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(0, client.Source.Ownership.Count);
        Assert.Equal(0, client.SessionManager.SubscriptionManager.MonitoredItemCount);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task WhenTheSubjectOfTheClientItselfIsDetachedDuringALoad_ThenNoNewSubjectStaysAttached(bool isAncestorDetached, bool isCanceled)
    {
        // Arrange: the load has created the address below the person when the person leaves the graph.
        var graph = new PersonInGraph();
        await using var client = new ConnectedClient(graph.Person, ["Machine", "People", "People[0]"]);
        using var cancellation = new CancellationTokenSource();
        var hold = client.HoldBrowse(AddressNode);
        var load = client.LoadAsync(cancellation.Token);
        await hold.Reached.WaitAsync(TestTimeouts.Default);
        var address = Assert.Single(graph.AttachedAddresses);

        // Act
        await Task.Run(isAncestorDetached ? graph.DetachAncestor : graph.DetachPerson).WaitAsync(TestTimeouts.Default);
        if (isCanceled)
        {
            await cancellation.CancelAsync();
        }
        hold.Release();
        var exception = await Record.ExceptionAsync(() => load.WaitAsync(TestTimeouts.Default));

        // Assert: a load that failed would be retried for as long as the person stays detached.
        Assert.Equal(isCanceled, exception is OperationCanceledException);
        Assert.Equal(isCanceled, exception is not null);
        Assert.Null(graph.Person.Address);
        Assert.Equal(0, client.Source.Ownership.Count);
        Assert.False(graph.Lifecycle.TryRunWhileAttached(address, () => { }));
        Assert.DoesNotContain(address, graph.Registry.KnownSubjects.Keys);
        Assert.Contains(address, graph.Handler.DetachedSubjects);
        Assert.Equal(!isCanceled, client.Logger.Warnings.Any(IsDetachedRootWarning));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTheSubjectOfTheClientItselfIsDetachedBeforeALoad_ThenTheLoadEndsWithAWarning(bool isAncestorDetached)
    {
        // Arrange
        var graph = new PersonInGraph();
        await using var client = new ConnectedClient(graph.Person, ["Machine", "People", "People[0]"]);
        (isAncestorDetached ? (Action)graph.DetachAncestor : graph.DetachPerson)();

        // Act
        await client.LoadAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Null(graph.Person.Address);
        Assert.Empty(graph.AttachedAddresses);
        Assert.Equal(0, client.Source.Ownership.Count);
        Assert.Single(client.Logger.Warnings, IsDetachedRootWarning);
    }

    private static bool IsDetachedRootWarning(string message) => message.Contains("root subject is detached", StringComparison.Ordinal);

    [Fact]
    public async Task WhenTheSubjectOfTheClientItselfIsAttachedAgainAfterALoad_ThenARepeatedLoadMonitorsIt()
    {
        // Arrange
        var graph = new PersonInGraph();
        await using var client = new ConnectedClient(graph.Person, ["Machine", "People", "People[0]"]);
        var hold = client.HoldBrowse(AddressNode);
        var load = client.LoadAsync();
        await hold.Reached.WaitAsync(TestTimeouts.Default);
        await Task.Run(graph.DetachPerson).WaitAsync(TestTimeouts.Default);
        hold.Release();
        await load.WaitAsync(TestTimeouts.Default);

        // Act
        graph.AttachPerson();
        await client.LoadAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        var address = graph.Person.Address;
        Assert.NotNull(address?.TryGetRegisteredSubject());
        Assert.Equal(address, Assert.Single(graph.Registry.KnownSubjects.Keys.OfType<TestAddress>()));
        Assert.Contains(new PropertyReference(address, "City"), client.Source.Ownership.Properties);
    }

    [Fact]
    public async Task WhenAWriteOfTheApplicationIsStoredButNotAttachedYetDuringALoad_ThenItsSubjectIsKept()
    {
        // Arrange: the write is stopped after it stored the address and before the lifecycle attaches it.
        var graph = new PersonInGraph();
        await using var client = new ConnectedClient(graph.Person, ["Machine", "People", "People[0]"]);
        var address = new TestAddress();
        var stored = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        graph.WriteHook.AfterStore = value =>
        {
            if (ReferenceEquals(value, address))
            {
                stored.TrySetResult();
                loaded.Task.Wait(TestTimeouts.Default);
            }
        };
        var write = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => graph.Person.Address = address);
        await stored.Task.WaitAsync(TestTimeouts.Default);

        // Act
        await client.LoadAsync().WaitAsync(TestTimeouts.Default);
        loaded.TrySetResult();
        await write.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Same(address, graph.Person.Address);
        Assert.Same(address, Assert.Single(graph.Registry.KnownSubjects.Keys.OfType<TestAddress>()));
    }

    [Fact]
    public async Task WhenABrowseFailsAndTheLoadIsRetried_ThenOnlyTheRetryAssignsTheNewChild()
    {
        // Arrange
        await using var client = new ConnectedClient();
        client.Root.People = [new TestPerson { Address = null }];
        client.Channel.BeforeResponseAsync = request =>
            request is BrowseRequest browse && browse.NodesToBrowse.Any(description => description.NodeId == new NodeId(AddressNode, 2))
                ? Task.FromException(new ServiceResultException(StatusCodes.BadTimeout))
                : Task.CompletedTask;
        await Assert.ThrowsAsync<ServiceResultException>(client.LoadAsync);
        var addressAfterFailure = client.Root.People[0].Address;
        client.Channel.BeforeResponseAsync = null;

        // Act
        await client.LoadAsync();

        // Assert
        Assert.Null(addressAfterFailure);
        Assert.NotNull(client.Root.People[0].Address);
        Assert.Equal(3, client.SessionManager.SubscriptionManager.MonitoredItemCount);
    }

    /// <summary>
    /// A source with a session that <see cref="Channel"/> answers.
    /// </summary>
    private sealed class ConnectedClient : IAsyncDisposable
    {
        public ConnectedClient(IInterceptorSubject? subject = null, string[]? rootPath = null)
        {
            var configuration = CreateConfiguration();
            configuration.RootPath = rootPath ?? ["Machine"];
            configuration.DefaultSamplingInterval = 0; // Registers the items for read-after-write.
            configuration.TypeResolver = TypeResolver;
            configuration.SubjectFactory = SubjectFactory;

            Source = subject is null
                ? CreateClientSource(configuration: configuration)
                : new OpcUaSubjectClientSource(subject, configuration, Logger);
            Channel = new FakeServerChannel(configuration.ResolvedTelemetryContext) { Browse = Browse };
            SessionManager = new SessionManager(
                Source, new SubjectPropertyWriter(Source, NullLogger.Instance), configuration,
                Source.PollingMetrics, Source.ReadAfterWriteMetrics, NullLogger.Instance);
            SessionManager.SetSession(Channel.CreateSession());
            typeof(OpcUaSubjectClientSource)
                .GetField("_sessionManager", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(Source, SessionManager);
        }

        public OpcUaSubjectClientSource Source { get; }

        public SessionManager SessionManager { get; }

        public FakeServerChannel Channel { get; }

        /// <summary>Gets the logger of a source with an own subject.</summary>
        public RecordingLogger Logger { get; } = new();

        public StringTypeResolver TypeResolver { get; } = new();

        public HookedSubjectFactory SubjectFactory { get; } = new();

        public TestRoot Root => (TestRoot)Source.RootSubject;

        public Task LoadAsync() => LoadAsync(CancellationToken.None);

        public Task LoadAsync(CancellationToken cancellationToken) => Task.Run(
            () => Source.LoadSubjectAndSubscribeAsync(SessionManager, SessionManager.CurrentSession!, cancellationToken), CancellationToken.None);

        public RequestHold HoldBrowse(string node) =>
            Hold(request => request is BrowseRequest browse && browse.NodesToBrowse.Any(description => description.NodeId == new NodeId(node, 2)));

        public RequestHold Hold(Func<IServiceRequest, bool> isHeld)
        {
            var hold = new RequestHold();
            Channel.BeforeResponseAsync = request => isHeld(request) ? hold.WaitAsync() : Task.CompletedTask;
            return hold;
        }

        // Disposes the session manager as well.
        public ValueTask DisposeAsync() => Source.DisposeAsync();

        private static ReferenceDescriptionCollection Browse(NodeId nodeId) => nodeId.Identifier switch
        {
            Objects.ObjectsFolder => [CreateReference("Machine", "Machine", NodeClass.Object)],
            "Machine" => [CreateReference("People", "People", NodeClass.Object)],
            "People" => [CreateReference("People[0]", "Person", NodeClass.Object)],
            "Person" =>
            [
                CreateReference("FirstName", FirstNameNode, NodeClass.Variable),
                CreateReference("Nickname", NicknameNode, NodeClass.Variable), // Not in the model, so it is added.
                CreateReference("Address", AddressNode, NodeClass.Object)
            ],
            AddressNode => [CreateReference("City", CityNode, NodeClass.Variable)],
            _ => []
        };

        private static ReferenceDescription CreateReference(string browseName, string nodeId, NodeClass nodeClass) => new()
        {
            NodeId = new NodeId(nodeId, 2),
            BrowseName = new QualifiedName(browseName, 2),
            NodeClass = nodeClass
        };
    }

    /// <summary>
    /// A person without an address in the graph Top.Machine.People[0], which it inherits its context from.
    /// </summary>
    private sealed class PersonInGraph
    {
        private readonly RegisteredSubjectProperty _machineProperty;

        public PersonInGraph()
        {
            var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry().WithLifecycle();
            context.AddService(WriteHook);
            context.AddService<ILifecycleHandler>(Handler);
            Top = new DynamicSubject(context);
            object? machine = null;
            _machineProperty = Top.TryGetRegisteredSubject()!.AddProperty(
                "Machine", typeof(TestRoot), _ => machine, (_, value) => machine = value, new PathAttribute("opc", "Machine"));
            AttachAncestor();
            AttachPerson();

            Registry = context.TryGetService<ISubjectRegistry>()!;
            Lifecycle = context.TryGetLifecycleInterceptor()!;
            Lifecycle.SubjectAttached += change =>
            {
                if (change.Subject is TestAddress address)
                {
                    AttachedAddresses.Add(address);
                }
            };
        }

        public DynamicSubject Top { get; }

        public TestRoot Machine { get; } = new();

        public TestPerson Person { get; } = new() { Address = null };

        public WriteHook WriteHook { get; } = new();

        public DetachRecorder Handler { get; } = new();

        public ISubjectRegistry Registry { get; }

        public LifecycleInterceptor Lifecycle { get; }

        public List<TestAddress> AttachedAddresses { get; } = [];

        public void AttachPerson() => Machine.People = [Person];

        public void DetachPerson() => Machine.People = [];

        public void AttachAncestor() => _machineProperty.SetValue(Machine);

        public void DetachAncestor() => _machineProperty.SetValue(null);
    }

    private sealed class DetachRecorder : ILifecycleHandler
    {
        public List<IInterceptorSubject> DetachedSubjects { get; } = [];

        public void HandleLifecycleChange(SubjectLifecycleChange change)
        {
            if (change.IsContextDetach)
            {
                DetachedSubjects.Add(change.Subject);
            }
        }
    }

    [RunsAfter(typeof(LifecycleInterceptor))]
    private sealed class WriteHook : IWriteInterceptor
    {
        /// <summary>Called with a value that is stored and that the lifecycle has not processed yet.</summary>
        public Action<object?>? AfterStore { get; set; }

        public void WriteProperty<TProperty>(ref PropertyWriteContext<TProperty> context, WriteInterceptionDelegate<TProperty> next)
        {
            next(ref context);
            AfterStore?.Invoke(context.NewValue);
        }
    }

    private sealed class RequestHold
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Reached => _reached.Task;

        public Task WaitAsync()
        {
            _reached.TrySetResult();
            return _released.Task;
        }

        public void Release() => _released.TrySetResult();
    }

    private sealed class StringTypeResolver() : OpcUaTypeResolver(NullLogger<OpcUaTypeResolver>.Instance)
    {
        public Action? BeforeResolve { get; set; }

        public override Task<IReadOnlyDictionary<NodeId, Type?>> ResolveVariableNodeTypesAsync(
            ISession session, IReadOnlyCollection<ReferenceDescription> variables, CancellationToken cancellationToken)
        {
            BeforeResolve?.Invoke();
            return Task.FromResult<IReadOnlyDictionary<NodeId, Type?>>(variables.ToDictionary(
                variable => (NodeId)variable.NodeId, _ => (Type?)typeof(string)));
        }
    }

    private sealed class HookedSubjectFactory() : OpcUaSubjectFactory(DefaultSubjectFactory.Instance)
    {
        public Action? BeforeCreate { get; set; }

        public override Task<IInterceptorSubject> CreateCollectionSubjectAsync(
            RegisteredSubjectProperty property, ReferenceDescription node, object? index, ISession session, CancellationToken cancellationToken)
        {
            BeforeCreate?.Invoke();
            return base.CreateCollectionSubjectAsync(property, node, index, session, cancellationToken);
        }
    }
}
