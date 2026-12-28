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
    public async Task WhenTwoPropertiesMapToOneNode_ThenBothAreUpdated()
    {
        // Act
        var root = await PollAsync("polled", nameof(TestRoot.Name), nameof(TestRoot.Number_Unit));

        // Assert
        Assert.Equal("polled", root.Name);
        Assert.Equal("polled", root.Number_Unit);
    }

    [Fact]
    public async Task WhenOnePropertyMapsToTwoNodes_ThenBothArePolled()
    {
        // Arrange
        await using var source = CreateClientSource();
        var property = new RegisteredSubject((TestRoot)source.RootSubject).TryGetProperty(nameof(TestRoot.Name))!;
        await using var manager = new PollingManager(
            source,
            sessionProvider: () => default,
            new SubjectPropertyWriter(source, NullLogger.Instance),
            CreateConfiguration(),
            new PollingMetrics(),
            reportError: static _ => { },
            NullLogger.Instance);

        // Act
        foreach (var nodeName in new[] { "First", "Second" })
        {
            manager.AddItem(new MonitoredItem(NullTelemetryContext.Instance)
            {
                StartNodeId = new NodeId(nodeName, 2),
                AttributeId = Opc.Ua.Attributes.Value,
                Handle = property
            });
        }

        // Assert
        Assert.Equal(2, manager.PollingItemCount);
    }

    [Fact]
    public async Task WhenAPolledValueHasTheTypeOfTheNode_ThenItIsConvertedToTheTypeOfTheProperty()
    {
        // Act
        var root = await PollAsync(1.5d, nameof(TestRoot.Number));

        // Assert
        Assert.Equal(1.5m, root.Number);
    }

    /// <summary>
    /// Polls one node with the given value for the given properties until each of them has received a value.
    /// </summary>
    private static async Task<TestRoot> PollAsync(object nodeValue, params string[] propertyNames)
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
            .ReturnsAsync((RequestHeader _, double _, TimestampsToReturn _, ReadValueIdCollection nodesToRead, CancellationToken _) => new ReadResponse
            {
                ResponseHeader = new ResponseHeader(),
                Results = new DataValueCollection(nodesToRead.Select(_ => new DataValue
                {
                    Value = nodeValue,
                    SourceTimestamp = DateTime.UtcNow,
                    StatusCode = StatusCodes.Good
                })),
                DiagnosticInfos = []
            });

        await using var source = CreateClientSource();
        var root = (TestRoot)source.RootSubject;
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await propertyWriter.LoadInitialStateAndResumeAsync(CancellationToken.None);

        var configuration = CreateConfiguration();
        configuration.PollingInterval = TimeSpan.FromMilliseconds(10);
        var metrics = new PollingMetrics();
        await using var manager = new PollingManager(
            source,
            sessionProvider: () => (session.Object, CancellationToken.None),
            propertyWriter,
            configuration,
            metrics,
            reportError: static _ => { },
            NullLogger.Instance);
        foreach (var propertyName in propertyNames)
        {
            manager.AddItem(new MonitoredItem(NullTelemetryContext.Instance)
            {
                StartNodeId = new NodeId("Shared", 2),
                AttributeId = Opc.Ua.Attributes.Value,
                Handle = new RegisteredSubject(root).TryGetProperty(propertyName)!
            });
        }

        manager.Start();
        await AsyncTestHelpers.WaitUntilAsync(
            () => metrics.TotalReads >= 2 * propertyNames.Length,
            message: "Every property should be polled twice, so the first poll was applied.",
            pollInterval: TimeSpan.FromMilliseconds(10));
        return root;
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
}
