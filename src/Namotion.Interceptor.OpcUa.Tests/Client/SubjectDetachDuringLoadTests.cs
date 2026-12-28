using Namotion.Interceptor.OpcUa.Client;
using Namotion.Interceptor.OpcUa.Client.Connection;
using Namotion.Interceptor.OpcUa.Tests.Integration.Testing;
using Namotion.Interceptor.Testing;
using Opc.Ua;
using static Namotion.Interceptor.OpcUa.Tests.Client.ClientSourceTestFactory;

namespace Namotion.Interceptor.OpcUa.Tests.Client;

/// <summary>
/// A subject detached while a load holds the structure lock: the detach runs under the context's lifecycle lock, which
/// the load's own structural writes take too, so it must neither wait for the load nor leave behind what the load
/// tracked for the subject.
/// </summary>
public class SubjectDetachDuringLoadTests
{
    private static readonly NodeId MachineNodeId = new("Machine", 2);
    private static readonly NodeId PeopleNodeId = new("People", 2);

    [Fact]
    public async Task WhenARetriedLoadShrinksACollection_ThenTheDetachOfTheRemovedChildDoesNotDeadlockTheLoad()
    {
        // Arrange - a first load found the root and two people, but nothing to monitor yet.
        var (source, sessionManager, propertyWriter, server) = CreateConnectedSource();
        await using var _ = source;
        await using var __ = sessionManager;
        server.PeopleCount = 2;
        await source.LoadSubjectFromServerAsync(sessionManager.CurrentSession!, CancellationToken.None);
        source.CompleteHealthCheck();
        var root = (TestRoot)source.RootSubject;
        Assert.Equal(2, root.People.Length);
        Assert.False(source.IsSubjectLoaded);

        // Act - the server now has one person with a variable, so the retried load detaches the second person on the
        // loading thread.
        server.PeopleCount = 1;
        server.HasVariables = true;
        await Task.Run(() => source.HandleHealthySessionAsync(sessionManager, propertyWriter, CancellationToken.None))
            .WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(source.IsSubjectLoaded);
        Assert.Single(root.People);
        Assert.Equal(1, sessionManager.SubscriptionManager.MonitoredItemCount);
    }

    [Fact]
    public async Task WhenTheFirstLoadShrinksALocalCollection_ThenTheDetachOfTheRemovedChildDoesNotDeadlockTheLoad()
    {
        // Arrange - the local model has more people than the server.
        var (source, sessionManager, _, server) = CreateConnectedSource();
        await using var _ = source;
        await using var __ = sessionManager;
        server.PeopleCount = 1;
        server.HasVariables = true;
        var root = (TestRoot)source.RootSubject;
        root.People = [new TestPerson(), new TestPerson()];

        // Act
        await Task.Run(() => source.LoadSubjectAndSubscribeAsync(sessionManager, sessionManager.CurrentSession!, CancellationToken.None))
            .WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(source.IsSubjectLoaded);
        Assert.Single(root.People);
    }

    [Fact]
    public async Task WhenAnotherThreadDetachesASubjectDuringARetriedLoad_ThenTheDetachDoesNotWaitForTheLoad()
    {
        // Arrange - the retried load is held in its browse of the People folder, with the structure lock held.
        var (source, sessionManager, propertyWriter, server) = CreateConnectedSource();
        await using var _ = source;
        await using var __ = sessionManager;
        server.PeopleCount = 2;
        await source.LoadSubjectFromServerAsync(sessionManager.CurrentSession!, CancellationToken.None);
        source.CompleteHealthCheck();
        var root = (TestRoot)source.RootSubject;

        server.HasVariables = true;
        var gate = server.HoldBrowse(PeopleNodeId);
        var check = Task.Run(() => source.HandleHealthySessionAsync(sessionManager, propertyWriter, CancellationToken.None));
        await gate.Reached.WaitAsync(TestTimeouts.Default);

        // Act - the application detaches an unrelated subject on its own thread, under the lifecycle lock that the load
        // takes for its next structural write.
        var detach = Task.Run(() => root.Sensor = null);
        var detachCompletedWhileTheLoadWasHeld = await Task.WhenAny(detach, Task.Delay(TestTimeouts.Default)) == detach;
        gate.Release();

        // Assert
        Assert.True(detachCompletedWhileTheLoadWasHeld, "The detach waited for the load that holds the structure lock.");
        await check.WaitAsync(TestTimeouts.Default);
        Assert.True(source.IsSubjectLoaded);
        Assert.Equal(2, sessionManager.SubscriptionManager.MonitoredItemCount);
    }

    [Fact]
    public async Task WhenASubjectIsDetachedBeforeARetriedLoadTracksIt_ThenItsItemsAndClaimsAreRemovedOnceTheLoadEnds()
    {
        // Arrange - the retried load set the collection and is held in its browse of the person, before it claims and
        // subscribes to the person's variable.
        var (source, sessionManager, propertyWriter, server) = CreateConnectedSource();
        await using var _ = source;
        await using var __ = sessionManager;
        server.PeopleCount = 1;
        await source.LoadSubjectFromServerAsync(sessionManager.CurrentSession!, CancellationToken.None);
        source.CompleteHealthCheck();
        var root = (TestRoot)source.RootSubject;
        var person = root.People[0];

        server.HasVariables = true;
        var gate = server.HoldBrowse(new NodeId("Person0", 2));
        var check = Task.Run(() => source.HandleHealthySessionAsync(sessionManager, propertyWriter, CancellationToken.None));
        await gate.Reached.WaitAsync(TestTimeouts.Default);

        // Act
        await Task.Run(() => root.People = []).WaitAsync(TestTimeouts.Default);
        gate.Release();
        await check.WaitAsync(TestTimeouts.Default);

        // Assert - the load found the variable, but nothing of the detached person stays tracked or claimed.
        Assert.True(source.IsSubjectLoaded);
        Assert.Equal(0, sessionManager.SubscriptionManager.MonitoredItemCount);
        Assert.DoesNotContain(source.Ownership.Properties, property => property.Subject == person);
        Assert.False(source.TryGetNodeId(new PropertyReference(person, nameof(TestPerson.FirstName)), out var _));
    }

    [Fact]
    public async Task WhenNoLoadRuns_ThenADetachRemovesTheItemsOfTheSubjectAtOnce()
    {
        // Arrange
        var (source, sessionManager, _, server) = CreateConnectedSource();
        await using var _ = source;
        await using var __ = sessionManager;
        server.PeopleCount = 1;
        server.HasVariables = true;
        await source.LoadSubjectAndSubscribeAsync(sessionManager, sessionManager.CurrentSession!, CancellationToken.None);
        var root = (TestRoot)source.RootSubject;
        Assert.Equal(1, sessionManager.SubscriptionManager.MonitoredItemCount);

        // Act
        root.People = [];

        // Assert
        Assert.Equal(0, sessionManager.SubscriptionManager.MonitoredItemCount);
        Assert.Equal(0, source.Ownership.Count);
    }

    private static (OpcUaSubjectClientSource Source, SessionManager SessionManager, Connectors.SubjectPropertyWriter PropertyWriter, FakeServer Server) CreateConnectedSource()
    {
        var configuration = CreateConfiguration();
        configuration.RootPath = ["Machine"];
        configuration.EnablePollingFallback = false;
        configuration.EnableReadAfterWrite = false;
        var source = CreateClientSource(configuration: configuration);
        var server = new FakeServer(new FakeServerChannel(configuration.ResolvedTelemetryContext));
        var (sessionManager, propertyWriter) = ConnectToFakeServer(source, configuration, server.Channel);
        return (source, sessionManager, propertyWriter, server);
    }

    /// <summary>
    /// A server with the root node Machine, a People folder with <see cref="PeopleCount"/> people, and a FirstName
    /// variable on each person once <see cref="HasVariables"/> is set.
    /// </summary>
    private sealed class FakeServer
    {
        private volatile BrowseGate? _gate;

        public FakeServer(FakeServerChannel channel)
        {
            Channel = channel;
            channel.Browse = Browse;
            channel.BeforeBrowseAsync = nodeId => _gate is { } gate && gate.NodeId == nodeId ? gate.WaitAsync() : Task.CompletedTask;
            channel.Read = _ => new DataValue(new Variant("value"), StatusCodes.Good, DateTime.UtcNow);
        }

        public FakeServerChannel Channel { get; }

        public int PeopleCount { get; set; }

        public bool HasVariables { get; set; }

        /// <summary>
        /// Holds the next browse of <paramref name="nodeId"/> until the returned gate is released.
        /// </summary>
        public BrowseGate HoldBrowse(NodeId nodeId) => _gate = new BrowseGate(nodeId);

        private ReferenceDescriptionCollection Browse(NodeId nodeId)
        {
            var references = new ReferenceDescriptionCollection();
            if (nodeId == ObjectIds.ObjectsFolder)
            {
                references.Add(FakeServerChannel.CreateReference("Machine", MachineNodeId, NodeClass.Object));
            }
            else if (nodeId == MachineNodeId)
            {
                references.Add(FakeServerChannel.CreateReference("People", PeopleNodeId, NodeClass.Object));
            }
            else if (nodeId == PeopleNodeId)
            {
                for (var i = 0; i < PeopleCount; i++)
                {
                    references.Add(FakeServerChannel.CreateReference($"People[{i}]", new NodeId("Person" + i, 2), NodeClass.Object));
                }
            }
            else if (HasVariables && nodeId.Identifier is string identifier && identifier.StartsWith("Person", StringComparison.Ordinal) &&
                     !identifier.Contains('.', StringComparison.Ordinal))
            {
                references.Add(FakeServerChannel.CreateReference(
                    nameof(TestPerson.FirstName), new NodeId(identifier + ".FirstName", 2), NodeClass.Variable));
            }

            return references;
        }
    }

    private sealed class BrowseGate(NodeId nodeId)
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public NodeId NodeId { get; } = nodeId;

        public Task Reached => _reached.Task;

        public Task WaitAsync()
        {
            _reached.TrySetResult();
            return _released.Task;
        }

        public void Release() => _released.TrySetResult();
    }
}
