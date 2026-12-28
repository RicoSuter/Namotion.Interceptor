using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Namotion.Interceptor.Connectors;
using Namotion.Interceptor.OpcUa.Client;
using Namotion.Interceptor.OpcUa.Client.Polling;
using Namotion.Interceptor.OpcUa.Tests.Integration.Testing;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Testing;
using Opc.Ua;
using Opc.Ua.Client;
using static Namotion.Interceptor.OpcUa.Tests.Client.ClientSourceTestFactory;

namespace Namotion.Interceptor.OpcUa.Tests.Client.Polling;

public class PollingManagerTests
{
    [Fact]
    public async Task WhenPollingItemsMutate_ThenCachedCountStaysCurrent()
    {
        // Arrange
        await using var source = CreateClientSource();
        var property = new RegisteredSubject((TestRoot)source.RootSubject)
            .TryGetProperty(nameof(TestRoot.Name))!;
        var item = new MonitoredItem(NullTelemetryContext.Instance)
        {
            StartNodeId = new NodeId("Name", 2),
            AttributeId = Opc.Ua.Attributes.Value,
            Handle = property
        };
        await using var manager = new PollingManager(
            source,
            sessionProvider: () => default,
            new SubjectPropertyWriter(source, NullLogger.Instance),
            CreateConfiguration(),
            new PollingMetrics(),
            reportError: static _ => { },
            NullLogger.Instance);

        // Act & Assert
        Assert.Equal(0, manager.PollingItemCount);
        manager.AddItem(item);
        Assert.Equal(1, manager.PollingItemCount);
        manager.AddItem(item);
        Assert.Equal(1, manager.PollingItemCount);
        manager.RemoveItemsForSubject(source.RootSubject);
        Assert.Equal(0, manager.PollingItemCount);
        manager.AddItem(item);
        Assert.Equal(1, manager.PollingItemCount);
        manager.Clear();
        Assert.Equal(0, manager.PollingItemCount);
        manager.AddItem(item);
        Assert.Equal(1, manager.PollingItemCount);
        await manager.DisposeAsync();
        Assert.Equal(0, manager.PollingItemCount);
        manager.AddItem(item);
        Assert.Equal(0, manager.PollingItemCount);
    }

    [Fact]
    public async Task WhenTwoPropertiesShareANode_ThenEachPollReadsTheNodeOnceAndUpdatesBoth()
    {
        // Arrange
        await using var source = CreateClientSource();
        var root = (TestRoot)source.RootSubject;
        var requestedNodeCounts = new List<int>();
        var session = CreateSession(nodesToRead =>
        {
            requestedNodeCounts.Add(nodesToRead.Count);
            return nodesToRead.Select(_ => new DataValue { Value = "polled", SourceTimestamp = DateTime.UtcNow, StatusCode = StatusCodes.Good });
        });
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await propertyWriter.LoadInitialStateAndResumeAsync(CancellationToken.None);
        await using var manager = CreatePollingManager(source, session.Object, propertyWriter);
        manager.AddItem(CreateItem(root, nameof(TestRoot.Name), "Shared"));
        manager.AddItem(CreateItem(root, nameof(TestRoot.Number_Unit), "Shared"));

        // Act
        await manager.PollItemsAsync(CancellationToken.None);

        // Assert
        Assert.Equal(2, manager.PollingItemCount);
        Assert.Equal([1], requestedNodeCounts);
        Assert.Equal(("polled", "polled"), (root.Name, root.Number_Unit));
    }

    [Fact]
    public async Task WhenAPropertyIsAddedToAPolledNode_ThenItGetsTheNodesValueAtTheNextPoll()
    {
        // Arrange
        await using var source = CreateClientSource();
        var root = (TestRoot)source.RootSubject;
        var session = CreateSession(nodesToRead =>
            nodesToRead.Select(_ => new DataValue { Value = "polled", SourceTimestamp = DateTime.UtcNow, StatusCode = StatusCodes.Good }));
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await propertyWriter.LoadInitialStateAndResumeAsync(CancellationToken.None);
        await using var manager = CreatePollingManager(source, session.Object, propertyWriter);
        manager.AddItem(CreateItem(root, nameof(TestRoot.Name), "Shared"));
        await manager.PollItemsAsync(CancellationToken.None);

        // Act - the node's value has not changed since the last poll.
        manager.AddItem(CreateItem(root, nameof(TestRoot.Number_Unit), "Shared"));
        await manager.PollItemsAsync(CancellationToken.None);

        // Assert
        Assert.Equal("polled", root.Number_Unit);
    }

    [Fact]
    public async Task WhenOnePropertyOfASharedNodeIsDetached_ThenTheOtherOneIsStillUpdated()
    {
        // Arrange
        await using var source = CreateClientSource();
        var root = (TestRoot)source.RootSubject;
        var otherSubject = new TestRoot(source.RootSubject.Context);
        var session = CreateSession(nodesToRead =>
            nodesToRead.Select(_ => new DataValue { Value = "polled", SourceTimestamp = DateTime.UtcNow, StatusCode = StatusCodes.Good }));
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await propertyWriter.LoadInitialStateAndResumeAsync(CancellationToken.None);
        await using var manager = CreatePollingManager(source, session.Object, propertyWriter);
        manager.AddItem(CreateItem(root, nameof(TestRoot.Name), "Shared"));
        manager.AddItem(CreateItem(otherSubject, nameof(TestRoot.Name), "Shared"));

        // Act
        manager.RemoveItemsForSubject(otherSubject);
        await manager.PollItemsAsync(CancellationToken.None);

        // Assert
        Assert.Equal(1, manager.PollingItemCount);
        Assert.Equal("polled", root.Name);
        Assert.NotEqual("polled", otherSubject.Name);
    }

    [Fact]
    public async Task WhenAPolledValueHasAnotherTypeThanItsProperty_ThenItIsConvertedWithTheValueConverter()
    {
        // Arrange
        await using var source = CreateClientSource();
        var root = (TestRoot)source.RootSubject;
        var session = CreateSession(nodesToRead =>
            nodesToRead.Select(_ => new DataValue { Value = 1.5d, SourceTimestamp = DateTime.UtcNow, StatusCode = StatusCodes.Good }));
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await propertyWriter.LoadInitialStateAndResumeAsync(CancellationToken.None);
        await using var manager = CreatePollingManager(source, session.Object, propertyWriter);
        manager.AddItem(CreateItem(root, nameof(TestRoot.Number), "Number"));

        // Act
        await manager.PollItemsAsync(CancellationToken.None);

        // Assert
        Assert.Equal(1.5m, root.Number);
    }

    [Fact]
    public async Task WhenAPropertyIsAddedToAPolledNodeDuringAPoll_ThenTheNextPollWritesTheNodesValueToIt()
    {
        // Arrange
        await using var source = CreateClientSource();
        var root = (TestRoot)source.RootSubject;
        PollingManager? manager = null;
        var addedItem = CreateItem(root, nameof(TestRoot.Number_Unit), "Shared");
        var session = CreateSession(nodesToRead =>
        {
            // After the poll took its snapshot of the node's entry and before it writes the value read.
            manager!.AddItem(addedItem);
            return nodesToRead.Select(_ => new DataValue { Value = "polled", SourceTimestamp = DateTime.UtcNow, StatusCode = StatusCodes.Good });
        });
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await propertyWriter.LoadInitialStateAndResumeAsync(CancellationToken.None);
        await using var pollingManager = manager = CreatePollingManager(source, session.Object, propertyWriter);
        manager.AddItem(CreateItem(root, nameof(TestRoot.Name), "Shared"));

        // Act
        await manager.PollItemsAsync(CancellationToken.None);
        await manager.PollItemsAsync(CancellationToken.None);

        // Assert
        Assert.Equal(("polled", "polled"), (root.Name, root.Number_Unit));
        Assert.Equal(2, manager.PollingItemCount);
    }

    [Fact]
    public async Task WhenAPolledPropertyIsDetachedDuringAPoll_ThenTheValueReadIsNotWrittenToIt()
    {
        // Arrange
        await using var source = CreateClientSource();
        var root = (TestRoot)source.RootSubject;
        var otherSubject = new TestRoot(source.RootSubject.Context);
        PollingManager? manager = null;
        var session = CreateSession(nodesToRead =>
        {
            // After the poll took its snapshot of the node's entry and before it writes the value read.
            manager!.RemoveItemsForSubject(otherSubject);
            return nodesToRead.Select(_ => new DataValue { Value = "polled", SourceTimestamp = DateTime.UtcNow, StatusCode = StatusCodes.Good });
        });
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await propertyWriter.LoadInitialStateAndResumeAsync(CancellationToken.None);
        await using var pollingManager = manager = CreatePollingManager(source, session.Object, propertyWriter);
        manager.AddItem(CreateItem(root, nameof(TestRoot.Name), "Shared"));
        manager.AddItem(CreateItem(otherSubject, nameof(TestRoot.Name), "Shared"));

        // Act
        await manager.PollItemsAsync(CancellationToken.None);
        await manager.PollItemsAsync(CancellationToken.None);

        // Assert
        Assert.Equal("polled", root.Name);
        Assert.NotEqual("polled", otherSubject.Name);
        Assert.Equal(1, manager.PollingItemCount);
    }

    [Fact]
    public async Task WhenTheSessionChanges_ThenAFailureThatContinuesIsAWarningAgain()
    {
        // Arrange
        await using var source = CreateClientSource();
        var root = (TestRoot)source.RootSubject;
        static IEnumerable<DataValue> Fail(ReadValueIdCollection nodesToRead) =>
            nodesToRead.Select(_ => new DataValue { StatusCode = StatusCodes.BadNodeIdUnknown });
        var firstSession = CreateSession(Fail);
        var secondSession = CreateSession(Fail);
        var currentSession = firstSession.Object;
        var logger = new RecordingLogger();
        await using var manager = new PollingManager(
            source,
            sessionProvider: () => (currentSession, CancellationToken.None),
            new SubjectPropertyWriter(source, NullLogger.Instance),
            CreateConfiguration(),
            new PollingMetrics(),
            reportError: static _ => { },
            logger);
        manager.AddItem(CreateItem(root, nameof(TestRoot.Name), "Name"));
        await manager.PollItemsAsync(CancellationToken.None);
        await manager.PollItemsAsync(CancellationToken.None);

        // Act
        currentSession = secondSession.Object;
        await manager.PollItemsAsync(CancellationToken.None);

        // Assert - one for the first session, one for the second.
        Assert.Equal(2, logger.Warnings.Count(message => message.StartsWith("Polling read failed", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenShutdownEndsABatchRead_ThenItDoesNotRecordPollingFailures(
        bool throwOperationCanceledException)
    {
        // Arrange
        await using var source = CreateClientSource();
        var readStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        long readStartedTimestamp = 0;
        var reportedErrors = new System.Collections.Concurrent.ConcurrentQueue<Exception>();

        async Task<ReadResponse> WaitForCancellationAsync(CancellationToken cancellationToken)
        {
            Interlocked.Exchange(ref readStartedTimestamp, Stopwatch.GetTimestamp());
            readStarted.TrySetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                throw new InvalidOperationException("The cancellation wait completed without cancellation.");
            }
            catch (OperationCanceledException) when (!throwOperationCanceledException)
            {
                throw new ObjectDisposedException(nameof(ISession));
            }
        }

        var session = new Mock<ISession>();
        session.SetupGet(value => value.Connected).Returns(true);
        session
            .Setup(value => value.ReadAsync(
                It.IsAny<RequestHeader>(),
                It.IsAny<double>(),
                It.IsAny<TimestampsToReturn>(),
                It.IsAny<ReadValueIdCollection>(),
                It.IsAny<CancellationToken>()))
            .Returns((RequestHeader _, double _, TimestampsToReturn _, ReadValueIdCollection _, CancellationToken cancellationToken) =>
                WaitForCancellationAsync(cancellationToken));

        var configuration = CreateConfiguration();
        configuration.PollingInterval = TimeSpan.FromMilliseconds(1);
        configuration.PollingCircuitBreakerThreshold = 1;
        configuration.PollingDisposalTimeout = TestTimeouts.Default;

        var property = new RegisteredSubject((TestRoot)source.RootSubject)
            .TryGetProperty(nameof(TestRoot.Name))!;
        var item = new MonitoredItem(NullTelemetryContext.Instance)
        {
            StartNodeId = new NodeId("Name", 2),
            AttributeId = Opc.Ua.Attributes.Value,
            Handle = property
        };

        var metrics = new PollingMetrics();
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await using var manager = new PollingManager(
            source,
            sessionProvider: () => (session.Object, CancellationToken.None),
            propertyWriter,
            configuration,
            metrics,
            reportedErrors.Enqueue,
            NullLogger.Instance);
        manager.AddItem(item);

        // Act
        manager.Start();
        await readStarted.Task.WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(
            () => Stopwatch.GetElapsedTime(Volatile.Read(ref readStartedTimestamp)) > configuration.PollingInterval,
            pollInterval: TimeSpan.FromMilliseconds(1));
        await manager.DisposeAsync();

        // Assert
        Assert.Equal(
            (FailedReads: 0L, SlowPolls: 0L, CircuitBreakerTrips: 0L, IsCircuitOpen: false),
            (metrics.FailedReads, metrics.SlowPolls, metrics.CircuitBreakerTrips, manager.IsCircuitOpen));
        Assert.Empty(reportedErrors);
        Assert.Null(source.Diagnostics.LastError);
    }

    [Fact]
    public async Task WhenTheSessionLifetimeEndsDuringAPoll_ThenTheReadEndsAndIsSkippedQuietly()
    {
        // Arrange
        await using var source = CreateClientSource();
        var readStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reportedErrors = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        using var sessionLifetime = new CancellationTokenSource();
        var pollCount = 0;

        // Ends only through the request's token, as the SDK does for a request on a channel the client disposed.
        async Task<ReadResponse> WaitForCancellationAsync(CancellationToken cancellationToken)
        {
            readStarted.TrySetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                throw new InvalidOperationException("The cancellation wait completed without cancellation.");
            }
            catch (OperationCanceledException)
            {
                readEnded.TrySetResult();
                throw new ServiceResultException(StatusCodes.BadRequestInterrupted);
            }
        }

        var session = new Mock<ISession>();
        session.SetupGet(value => value.Connected).Returns(true);
        session
            .Setup(value => value.ReadAsync(
                It.IsAny<RequestHeader>(),
                It.IsAny<double>(),
                It.IsAny<TimestampsToReturn>(),
                It.IsAny<ReadValueIdCollection>(),
                It.IsAny<CancellationToken>()))
            .Returns((RequestHeader _, double _, TimestampsToReturn _, ReadValueIdCollection _, CancellationToken cancellationToken) =>
                WaitForCancellationAsync(cancellationToken));

        var configuration = CreateConfiguration();
        configuration.PollingInterval = TimeSpan.FromMilliseconds(1);
        configuration.PollingCircuitBreakerThreshold = 1;
        configuration.PollingDisposalTimeout = TestTimeouts.Default;

        var property = new RegisteredSubject((TestRoot)source.RootSubject)
            .TryGetProperty(nameof(TestRoot.Name))!;
        var item = new MonitoredItem(NullTelemetryContext.Instance)
        {
            StartNodeId = new NodeId("Name", 2),
            AttributeId = Opc.Ua.Attributes.Value,
            Handle = property
        };

        var metrics = new PollingMetrics();
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await using var manager = new PollingManager(
            source,
            sessionProvider: () =>
            {
                Interlocked.Increment(ref pollCount);
                return (session.Object, sessionLifetime.Token);
            },
            propertyWriter,
            configuration,
            metrics,
            reportedErrors.Enqueue,
            NullLogger.Instance);
        manager.AddItem(item);
        manager.Start();
        await readStarted.Task.WaitAsync(TestTimeouts.Default);

        // Act
        await sessionLifetime.CancelAsync();
        await readEnded.Task.WaitAsync(TestTimeouts.Default);

        // The poll that issued the read has finished once the next one asks for the session.
        var pollCountAtReadEnd = Volatile.Read(ref pollCount);
        await AsyncTestHelpers.WaitUntilAsync(
            () => Volatile.Read(ref pollCount) > pollCountAtReadEnd,
            message: "No poll followed the one whose session ended.");
        await manager.DisposeAsync();

        // Assert
        Assert.Equal(
            (FailedReads: 0L, SlowPolls: 0L, CircuitBreakerTrips: 0L, IsCircuitOpen: false),
            (metrics.FailedReads, metrics.SlowPolls, metrics.CircuitBreakerTrips, manager.IsCircuitOpen));
        Assert.Empty(reportedErrors);
        Assert.Null(source.Diagnostics.LastError);
    }

    [Fact]
    public async Task WhenBatchReadThrows_ThenSourceReportsFailureOnceAndKeepsItAfterRecovery()
    {
        // Arrange
        await using var source = CreateClientSource();
        var error = new InvalidOperationException("poll failed");
        var reported = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reportedErrors = new System.Collections.Concurrent.ConcurrentQueue<Exception>();

        void ReportError(Exception exception)
        {
            reportedErrors.Enqueue(exception);
            source.ReportBackgroundError(exception);
            reported.TrySetResult();
        }

        var session = new Mock<ISession>();
        session.SetupGet(value => value.Connected).Returns(true);
        var readAttempts = 0;
        var goodResponse = new ReadResponse
        {
            ResponseHeader = new ResponseHeader(),
            Results =
            [
                new DataValue
                {
                    Value = "recovered",
                    SourceTimestamp = DateTime.UtcNow,
                    StatusCode = StatusCodes.Good
                }
            ],
            DiagnosticInfos = []
        };
        session
            .Setup(value => value.ReadAsync(
                It.IsAny<RequestHeader>(),
                It.IsAny<double>(),
                It.IsAny<TimestampsToReturn>(),
                It.IsAny<ReadValueIdCollection>(),
                It.IsAny<CancellationToken>()))
            .Returns(() => Interlocked.Increment(ref readAttempts) == 1
                ? Task.FromException<ReadResponse>(error)
                : Task.FromResult(goodResponse));

        var configuration = CreateConfiguration();
        configuration.PollingInterval = TimeSpan.FromMilliseconds(100);
        configuration.PollingDisposalTimeout = TestTimeouts.Default;

        var property = new RegisteredSubject((TestRoot)source.RootSubject)
            .TryGetProperty(nameof(TestRoot.Name))!;
        var item = new MonitoredItem(NullTelemetryContext.Instance)
        {
            StartNodeId = new NodeId("Name", 2),
            AttributeId = Opc.Ua.Attributes.Value,
            Handle = property
        };

        var metrics = new PollingMetrics();
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await using var manager = new PollingManager(
            source,
            sessionProvider: () => (session.Object, CancellationToken.None),
            propertyWriter,
            configuration,
            metrics,
            ReportError,
            NullLogger.Instance);
        manager.AddItem(item);

        // Act
        manager.Start();
        await reported.Task.WaitAsync(TestTimeouts.Default);
        await manager.DisposeAsync();

        // Assert
        var errors = reportedErrors.ToArray();
        Assert.All(errors, reportedError => Assert.Same(error, reportedError));
        Assert.Single(errors);
        Assert.Same(error, source.Diagnostics.LastError);

        source.NotifySessionHealthy();
        Assert.Same(error, source.Diagnostics.LastError);
    }

    [Fact]
    public async Task WhenAPolledNodeKeepsFailingWithTheSameStatus_ThenOnlyEachNewFailureIsAWarning()
    {
        // Arrange
        // Reads 1 to 3 fail, read 4 succeeds, reads from 5 on fail again.
        await using var source = CreateClientSource();
        var readCount = 0;
        var session = new Mock<ISession>();
        session.SetupGet(value => value.Connected).Returns(true);
        session
            .Setup(value => value.ReadAsync(
                It.IsAny<RequestHeader>(),
                It.IsAny<double>(),
                It.IsAny<TimestampsToReturn>(),
                It.IsAny<ReadValueIdCollection>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((RequestHeader requestHeader, double _, TimestampsToReturn _, ReadValueIdCollection nodesToRead, CancellationToken _) =>
            {
                var read = Interlocked.Increment(ref readCount);
                requestHeader.RequestHandle = (uint)read;
                return new ReadResponse
                {
                    ResponseHeader = new ResponseHeader { RequestHandle = (uint)read },
                    Results = new DataValueCollection(nodesToRead.Select(_ => new DataValue
                    {
                        Value = "polled",
                        SourceTimestamp = DateTime.UtcNow,
                        StatusCode = read == 4 ? StatusCodes.Good : StatusCodes.BadNodeIdUnknown
                    })),
                    DiagnosticInfos = []
                };
            });

        var configuration = CreateConfiguration();
        configuration.PollingInterval = TimeSpan.FromMilliseconds(10);
        configuration.PollingDisposalTimeout = TestTimeouts.Default;

        var registeredSubject = new RegisteredSubject((TestRoot)source.RootSubject);
        var metrics = new PollingMetrics();
        var logger = new RecordingLogger();
        await using var manager = new PollingManager(
            source,
            sessionProvider: () => (session.Object, CancellationToken.None),
            new SubjectPropertyWriter(source, NullLogger.Instance),
            configuration,
            metrics,
            _ => { },
            logger);
        manager.AddItem(new MonitoredItem(NullTelemetryContext.Instance)
        {
            StartNodeId = new NodeId("Polled", 2),
            AttributeId = Opc.Ua.Attributes.Value,
            Handle = registeredSubject.TryGetProperty(nameof(TestRoot.Name))!
        });

        // Act
        manager.Start();
        await AsyncTestHelpers.WaitUntilAsync(
            () => metrics.FailedReads >= 6,
            message: "The poll should fail three times, succeed once and fail again.",
            pollInterval: TimeSpan.FromMilliseconds(10));
        await manager.DisposeAsync();

        // Assert - a warning for the first failure and for the first one after the recovery.
        Assert.Equal(2, logger.Warnings.Count(message => message.StartsWith("Polling read failed", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task WhenTheServerLimitsNodesPerRead_ThenEachPolledReadStaysWithinItAndAMismatchedBatchFails()
    {
        // Arrange
        // Past the limit the SDK splits a read itself and only its last request would be checked against
        // the request handle, so the manager must keep every read within the limit.
        await using var source = CreateClientSource();
        var requestedNodeCounts = new System.Collections.Concurrent.ConcurrentQueue<int>();
        var nextHandle = 0;
        var session = new Mock<ISession>();
        session.SetupGet(value => value.Connected).Returns(true);
        session.SetupGet(value => value.OperationLimits).Returns(new OperationLimits { MaxNodesPerRead = 1 });
        session
            .Setup(value => value.ReadAsync(
                It.IsAny<RequestHeader>(),
                It.IsAny<double>(),
                It.IsAny<TimestampsToReturn>(),
                It.IsAny<ReadValueIdCollection>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((RequestHeader requestHeader, double _, TimestampsToReturn _, ReadValueIdCollection nodesToRead, CancellationToken _) =>
            {
                requestedNodeCounts.Enqueue(nodesToRead.Count);
                var handle = (uint)Interlocked.Increment(ref nextHandle);
                requestHeader.RequestHandle = handle;
                return new ReadResponse
                {
                    // Only the first request is answered for another request.
                    ResponseHeader = new ResponseHeader { RequestHandle = handle == 1 ? 99u : handle },
                    Results = new DataValueCollection(nodesToRead.Select(_ => new DataValue
                    {
                        Value = "polled",
                        SourceTimestamp = DateTime.UtcNow,
                        StatusCode = StatusCodes.Good
                    })),
                    DiagnosticInfos = []
                };
            });

        var configuration = CreateConfiguration();
        configuration.PollingInterval = TimeSpan.FromMilliseconds(10);
        configuration.PollingDisposalTimeout = TestTimeouts.Default;

        var registeredSubject = new RegisteredSubject((TestRoot)source.RootSubject);
        var metrics = new PollingMetrics();
        var reportedErrors = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        await using var manager = new PollingManager(
            source,
            sessionProvider: () => (session.Object, CancellationToken.None),
            new SubjectPropertyWriter(source, NullLogger.Instance),
            configuration,
            metrics,
            reportedErrors.Enqueue,
            NullLogger.Instance);

        foreach (var (name, index) in new[] { (nameof(TestRoot.Name), 0), (nameof(TestRoot.Number_Unit), 1) })
        {
            manager.AddItem(new MonitoredItem(NullTelemetryContext.Instance)
            {
                StartNodeId = new NodeId("Polled" + index, 2),
                AttributeId = Opc.Ua.Attributes.Value,
                Handle = registeredSubject.TryGetProperty(name)!
            });
        }

        // Act
        manager.Start();
        await AsyncTestHelpers.WaitUntilAsync(
            () => metrics.TotalReads >= 1 && metrics.FailedReads >= 1,
            message: "The poll should fail the mismatched batch and read the other one.",
            pollInterval: TimeSpan.FromMilliseconds(10));
        await manager.DisposeAsync();

        // Assert
        Assert.All(requestedNodeCounts, count => Assert.Equal(1, count));
        Assert.Equal(1, metrics.FailedReads);
        Assert.Collection(reportedErrors, error => Assert.IsType<OpcUaResponseMismatchException>(error));
    }

    private static PollingManager CreatePollingManager(
        OpcUaSubjectClientSource source, ISession session, SubjectPropertyWriter propertyWriter) =>
        new(
            source,
            sessionProvider: () => (session, CancellationToken.None),
            propertyWriter,
            CreateConfiguration(),
            new PollingMetrics(),
            reportError: static _ => { },
            NullLogger.Instance);

    private static Mock<ISession> CreateSession(Func<ReadValueIdCollection, IEnumerable<DataValue>> read)
    {
        var session = new Mock<ISession>();
        session.SetupGet(value => value.Connected).Returns(true);
        session
            .Setup(value => value.ReadAsync(
                It.IsAny<RequestHeader>(),
                It.IsAny<double>(),
                It.IsAny<TimestampsToReturn>(),
                It.IsAny<ReadValueIdCollection>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((RequestHeader _, double _, TimestampsToReturn _, ReadValueIdCollection nodesToRead, CancellationToken _) =>
                new ReadResponse
                {
                    ResponseHeader = new ResponseHeader(),
                    Results = new DataValueCollection(read(nodesToRead)),
                    DiagnosticInfos = []
                });
        return session;
    }

    private static MonitoredItem CreateItem(TestRoot subject, string propertyName, string nodeName) =>
        new(NullTelemetryContext.Instance)
        {
            StartNodeId = new NodeId(nodeName, 2),
            AttributeId = Opc.Ua.Attributes.Value,
            Handle = new RegisteredSubject(subject).TryGetProperty(propertyName)!
        };
}
