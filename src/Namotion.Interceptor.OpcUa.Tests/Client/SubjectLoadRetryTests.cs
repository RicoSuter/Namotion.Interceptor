using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Connectors;
using Namotion.Interceptor.Connectors.Monitoring;
using Namotion.Interceptor.OpcUa.Client;
using Namotion.Interceptor.OpcUa.Client.Connection;
using Namotion.Interceptor.OpcUa.Tests.Integration.Testing;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Testing;
using Opc.Ua;
using static Namotion.Interceptor.OpcUa.Tests.Client.ClientSourceTestFactory;

namespace Namotion.Interceptor.OpcUa.Tests.Client;

public class SubjectLoadRetryTests
{
    private static readonly NodeId MachineNodeId = new("Machine", 2);

    [Fact]
    public async Task WhenTheServerHasNoRootNode_ThenTheLoadIsRetriedWithAGrowingGap()
    {
        // Arrange
        var (source, sessionManager, _, server) = CreateConnectedSource();
        await using var _ = source;
        await using var __ = sessionManager;

        // Act
        var browsedChecks = await RunChecksAsync(source, server, async () =>
        {
            if (await source.TryLoadSubjectIfDueAsync(sessionManager.CurrentSession!, CancellationToken.None) is { } monitoredItems)
            {
                Assert.Empty(monitoredItems);
            }
        });

        // Assert
        Assert.Equal([1, 2, 4, 8, 16], browsedChecks);
        Assert.False(source.IsSubjectLoaded);
    }

    [Fact]
    public async Task WhenTheRootNodeHasNothingToMonitor_ThenTheSubjectIsNotLoadedAndTheRetriesBackOff()
    {
        // Arrange
        var (source, sessionManager, propertyWriter, server) = CreateConnectedSource();
        await using var _ = source;
        await using var __ = sessionManager;
        server.HasRoot = true;

        // Act
        var browsedChecks = await RunChecksAsync(source, server, () =>
            source.HandleHealthySessionAsync(sessionManager, propertyWriter, CancellationToken.None));

        // Assert
        Assert.Equal([1, 2, 4, 8, 16], browsedChecks);
        Assert.False(source.IsSubjectLoaded);
        Assert.Equal(0, server.Channel.Count<CreateSubscriptionRequest>());
    }

    [Fact]
    public async Task WhenTheLoadThrows_ThenTheRetriesBackOff()
    {
        // Arrange
        var (source, sessionManager, _, server) = CreateConnectedSource();
        await using var _ = source;
        await using var __ = sessionManager;
        server.Channel.BrowseError = new ServiceResultException(StatusCodes.BadTooManyOperations);

        // Act
        var browsedChecks = await RunChecksAsync(source, server, async () =>
        {
            if (await Record.ExceptionAsync(() => source.TryLoadSubjectIfDueAsync(sessionManager.CurrentSession!, CancellationToken.None)) is { } error)
            {
                Assert.IsType<ServiceResultException>(error);
            }
        });

        // Assert
        Assert.Equal([1, 2, 4, 8, 16], browsedChecks);
        Assert.False(source.IsSubjectLoaded);
    }

    [Fact]
    public async Task WhenTheRootNodeAppearsLater_ThenTheRetriedLoadMonitorsItsNodes()
    {
        // Arrange
        var (source, sessionManager, _, server) = CreateConnectedSource();
        await using var _ = source;
        await using var __ = sessionManager;
        await source.TryLoadSubjectIfDueAsync(sessionManager.CurrentSession!, CancellationToken.None);
        source.CompleteHealthCheck();

        // Act
        server.HasRoot = true;
        server.HasVariable = true;
        var monitoredItems = await source.TryLoadSubjectIfDueAsync(sessionManager.CurrentSession!, CancellationToken.None);

        // Assert
        var monitoredItem = Assert.Single(monitoredItems!);
        Assert.Equal(nameof(TestRoot.Name), ((RegisteredSubjectProperty)monitoredItem.Handle!).Name);
        Assert.True(source.IsSubjectLoaded);
    }

    [Fact]
    public async Task WhenAHealthCheckRetriesALoadThatFindsTheSubject_ThenItSubscribesWhileBufferingAndReadsTheValues()
    {
        // Arrange
        var (source, sessionManager, propertyWriter, server) = CreateConnectedSource();
        await using var _ = source;
        await using var __ = sessionManager;
        await source.LoadSubjectFromServerAsync(sessionManager.CurrentSession!, CancellationToken.None);
        source.CompleteHealthCheck();
        await propertyWriter.LoadInitialStateAndResumeAsync(CancellationToken.None);
        SourceState? stateWhileSubscribing = null;
        server.Channel.OnRequest = request =>
        {
            if (request is CreateMonitoredItemsRequest)
            {
                stateWhileSubscribing = source.State;
            }
        };

        // Act
        server.HasRoot = true;
        server.HasVariable = true;
        var runNextCheckAtOnce = await source.HandleHealthySessionAsync(sessionManager, propertyWriter, CancellationToken.None);

        // Assert
        Assert.False(runNextCheckAtOnce);
        Assert.True(source.IsSubjectLoaded);
        Assert.Equal(1, sessionManager.SubscriptionManager.MonitoredItemCount);
        Assert.Equal(SourceState.Synchronizing, stateWhileSubscribing);
        Assert.Equal(1, server.Channel.Count<ReadRequest>());
        Assert.Equal("value", ((TestRoot)source.RootSubject).Name);
        Assert.Equal(SourceState.Synchronized, source.State);
        Assert.NotNull(sessionManager.CurrentSession);
    }

    [Fact]
    public async Task WhenTheSubscriptionOfARetriedLoadFails_ThenTheSessionIsClearedWithoutAReadOfTheValues()
    {
        // Arrange
        var (source, sessionManager, propertyWriter, server) = CreateConnectedSource();
        await using var _ = source;
        await using var __ = sessionManager;
        await source.LoadSubjectFromServerAsync(sessionManager.CurrentSession!, CancellationToken.None);
        source.CompleteHealthCheck();
        server.Channel.CreateSubscriptionError = new ServiceResultException(StatusCodes.BadTooManySubscriptions);

        // Act
        server.HasRoot = true;
        server.HasVariable = true;
        await source.HandleHealthySessionAsync(sessionManager, propertyWriter, CancellationToken.None);

        // Assert - a reconnect subscribes to what the load claimed.
        Assert.Null(sessionManager.CurrentSession);
        Assert.True(source.IsSubjectLoaded);
        Assert.Equal(0, server.Channel.Count<ReadRequest>());
    }

    [Fact]
    public async Task WhenTheReadOfARetriedLoadFails_ThenTheSessionIsClearedAndNotHealedInTheSameCheck()
    {
        // Arrange - the node of the found variable is not created yet, so its item is kept for the health monitor.
        var logger = new RecordingLogger();
        var (source, sessionManager, propertyWriter, server) = CreateConnectedSource(logger);
        await using var _ = source;
        await using var __ = sessionManager;
        await source.LoadSubjectFromServerAsync(sessionManager.CurrentSession!, CancellationToken.None);
        source.CompleteHealthCheck();
        server.Channel.GetMonitoredItemStatus = _ => StatusCodes.BadNodeIdUnknown;
        server.Channel.ReadError = new ServiceResultException(StatusCodes.BadTimeout);

        // Act
        server.HasRoot = true;
        server.HasVariable = true;
        var runNextCheckAtOnce = await source.HandleHealthySessionAsync(sessionManager, propertyWriter, CancellationToken.None);

        // Assert
        Assert.False(runNextCheckAtOnce);
        Assert.Null(sessionManager.CurrentSession);
        Assert.Equal(1, server.Channel.Count<ReadRequest>());
        Assert.DoesNotContain(logger.Errors, message => message.StartsWith("Failed to heal", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenTheFirstConnectFoundNoRoot_ThenTheFirstHealthCheckDoesNotBrowseAgain()
    {
        // Arrange
        var (source, sessionManager, propertyWriter, server) = CreateConnectedSource();
        await using var _ = source;
        await using var __ = sessionManager;
        await source.LoadSubjectAndSubscribeAsync(sessionManager, sessionManager.CurrentSession!, CancellationToken.None);
        var browseCountAfterConnect = server.RootBrowseCount;

        // Act - the health loop runs its first check right after the connect.
        await source.HandleHealthySessionAsync(sessionManager, propertyWriter, CancellationToken.None);
        var browseCountAfterFirstCheck = server.RootBrowseCount;
        source.CompleteHealthCheck();
        await source.HandleHealthySessionAsync(sessionManager, propertyWriter, CancellationToken.None);

        // Assert
        Assert.Equal(1, browseCountAfterConnect);
        Assert.Equal(1, browseCountAfterFirstCheck);
        Assert.Equal(2, server.RootBrowseCount);
    }

    [Fact]
    public async Task WhenNoLoadFoundTheSubjectYet_ThenANewSessionLoadsItFromTheServer()
    {
        // Arrange
        var (source, sessionManager, _, server) = CreateConnectedSource();
        await using var _ = source;
        await using var __ = sessionManager;
        await source.LoadSubjectFromServerAsync(sessionManager.CurrentSession!, CancellationToken.None);

        // Act - well within the backoff of the health loop's retries.
        server.HasRoot = true;
        server.HasVariable = true;
        var monitoredItems = await source.CreateMonitoredItemsForSessionAsync(sessionManager.CurrentSession!, CancellationToken.None);

        // Assert
        Assert.Single(monitoredItems);
        Assert.True(source.IsSubjectLoaded);
    }

    [Fact]
    public async Task WhenANewSessionLoadsTheSubjectAgain_ThenTheBackoffStartsOver()
    {
        // Arrange - failed loads at checks 1, 2 and 4 leave a gap of four checks.
        var (source, sessionManager, _, server) = CreateConnectedSource();
        await using var _ = source;
        await using var __ = sessionManager;
        for (var check = 1; check <= 4; check++)
        {
            await source.TryLoadSubjectIfDueAsync(sessionManager.CurrentSession!, CancellationToken.None);
            source.CompleteHealthCheck();
        }

        // Act - the load of a reconnect, which fails too, then the next check.
        await source.CreateMonitoredItemsForSessionAsync(sessionManager.CurrentSession!, CancellationToken.None);
        source.CompleteHealthCheck();
        var browseCount = server.RootBrowseCount;
        await source.TryLoadSubjectIfDueAsync(sessionManager.CurrentSession!, CancellationToken.None);

        // Assert
        Assert.Equal(browseCount + 1, server.RootBrowseCount);
    }

    [Fact]
    public async Task WhenTheSubjectIsLoaded_ThenANewSessionRecreatesItsItemsWithoutBrowsing()
    {
        // Arrange
        var (source, sessionManager, _, server) = CreateConnectedSource();
        await using var _ = source;
        await using var __ = sessionManager;
        server.HasRoot = true;
        server.HasVariable = true;
        await source.LoadSubjectFromServerAsync(sessionManager.CurrentSession!, CancellationToken.None);
        var browseCount = server.RootBrowseCount;

        // Act
        var monitoredItems = await source.CreateMonitoredItemsForSessionAsync(sessionManager.CurrentSession!, CancellationToken.None);

        // Assert
        Assert.Single(monitoredItems);
        Assert.Equal(browseCount, server.RootBrowseCount);
    }

    [Fact]
    public async Task WhenTheSourceIsReset_ThenANewSessionLoadsTheSubjectAgain()
    {
        // Arrange
        var (source, sessionManager, _, server) = CreateConnectedSource();
        await using var _ = source;
        await using var __ = sessionManager;
        server.HasRoot = true;
        server.HasVariable = true;
        await source.LoadSubjectFromServerAsync(sessionManager.CurrentSession!, CancellationToken.None);
        var browseCount = server.RootBrowseCount;

        // Act
        source.Reset();
        await source.CreateMonitoredItemsForSessionAsync(sessionManager.CurrentSession!, CancellationToken.None);

        // Assert
        Assert.Equal(browseCount + 1, server.RootBrowseCount);
    }

    /// <summary>
    /// Runs 20 health checks with <paramref name="check"/> and returns the checks, counted from 1, that browsed for the
    /// root node.
    /// </summary>
    private static async Task<List<int>> RunChecksAsync(OpcUaSubjectClientSource source, FakeServer server, Func<Task> check)
    {
        var browsedChecks = new List<int>();
        for (var checkNumber = 1; checkNumber <= 20; checkNumber++)
        {
            var browseCount = server.RootBrowseCount;
            await check();
            source.CompleteHealthCheck();
            if (server.RootBrowseCount > browseCount)
            {
                browsedChecks.Add(checkNumber);
            }
        }

        return browsedChecks;
    }

    private static (OpcUaSubjectClientSource Source, SessionManager SessionManager, SubjectPropertyWriter PropertyWriter, FakeServer Server) CreateConnectedSource(
        ILogger? logger = null)
    {
        var configuration = CreateConfiguration();
        configuration.RootPath = ["Machine"];
        configuration.EnablePollingFallback = false;
        configuration.EnableReadAfterWrite = false;
        var source = CreateClientSource(configuration: configuration, logger: logger);
        var server = new FakeServer(new FakeServerChannel(configuration.ResolvedTelemetryContext));
        var (sessionManager, propertyWriter) = ConnectToFakeServer(source, configuration, server.Channel);
        return (source, sessionManager, propertyWriter, server);
    }

    /// <summary>
    /// A server that has the root node Machine once <see cref="HasRoot"/> is set, with a Name variable once
    /// <see cref="HasVariable"/> is set.
    /// </summary>
    private sealed class FakeServer
    {
        private int _rootBrowseCount;

        public FakeServer(FakeServerChannel channel)
        {
            Channel = channel;
            channel.Browse = Browse;
            channel.BeforeBrowseAsync = nodeId =>
            {
                if (nodeId == ObjectIds.ObjectsFolder)
                {
                    Interlocked.Increment(ref _rootBrowseCount);
                }

                return Task.CompletedTask;
            };
            channel.Read = _ => new DataValue(new Variant("value"), StatusCodes.Good, DateTime.UtcNow);
        }

        public FakeServerChannel Channel { get; }

        public bool HasRoot { get; set; }

        public bool HasVariable { get; set; }

        /// <summary>
        /// Gets how many browses for the root node reached the server, including those that failed.
        /// </summary>
        public int RootBrowseCount => Volatile.Read(ref _rootBrowseCount);

        private ReferenceDescriptionCollection Browse(NodeId nodeId)
        {
            var references = new ReferenceDescriptionCollection();
            if (nodeId == ObjectIds.ObjectsFolder && HasRoot)
            {
                references.Add(FakeServerChannel.CreateReference("Machine", MachineNodeId, NodeClass.Object));
            }
            else if (nodeId == MachineNodeId && HasVariable)
            {
                references.Add(FakeServerChannel.CreateReference(nameof(TestRoot.Name), new NodeId("Name", 2), NodeClass.Variable));
            }

            return references;
        }
    }
}
