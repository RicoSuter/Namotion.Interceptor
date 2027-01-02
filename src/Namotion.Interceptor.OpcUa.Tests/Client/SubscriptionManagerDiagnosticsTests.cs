using System.Collections.Concurrent;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Namotion.Interceptor.Connectors;
using Namotion.Interceptor.OpcUa.Client;
using Namotion.Interceptor.OpcUa.Client.Connection;
using Namotion.Interceptor.OpcUa.Client.Polling;
using Namotion.Interceptor.OpcUa.Client.ReadAfterWrite;
using Namotion.Interceptor.OpcUa.Client.Resilience;
using Namotion.Interceptor.OpcUa.Tests.Integration.Testing;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Opc.Ua;
using Opc.Ua.Client;
using static Namotion.Interceptor.OpcUa.Tests.Client.ClientSourceTestFactory;

namespace Namotion.Interceptor.OpcUa.Tests.Client;

public class SubscriptionManagerDiagnosticsTests
{
    [Fact]
    public async Task WhenTrackedStateMutates_ThenCachedCountsStayCurrent()
    {
        // Arrange
        var configuration = CreateConfiguration();
        await using var source = CreateClientSource(configuration: configuration);
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await using var manager = CreateManager(
            source,
            propertyWriter,
            configuration,
            new ConcurrentQueue<Exception>());
        var firstSubscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        var secondSubscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        var replacementSubscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        var property = new RegisteredSubject((TestRoot)source.RootSubject)
            .TryGetProperty(nameof(TestRoot.Name))!;
        var monitoredItem = new MonitoredItem(NullTelemetryContext.Instance)
        {
            StartNodeId = new NodeId("Name", 2),
            AttributeId = Opc.Ua.Attributes.Value,
            Handle = property
        };

        // Act & Assert
        Assert.Equal(
            (Subscriptions: 0, MonitoredItems: 0),
            (Subscriptions: manager.SubscriptionCount, MonitoredItems: manager.MonitoredItemCount));
        manager.UpdateTransferredSubscriptions([firstSubscription, secondSubscription]);
        Assert.Equal(2, manager.SubscriptionCount);
        manager.UpdateTransferredSubscriptions([replacementSubscription]);
        Assert.Equal(1, manager.SubscriptionCount);

        manager.TrackMonitoredItem(monitoredItem);
        Assert.Equal(1, manager.MonitoredItemCount);
        manager.TrackMonitoredItem(monitoredItem);
        Assert.Equal(1, manager.MonitoredItemCount);
        manager.RemoveItemsForSubject(source.RootSubject);
        Assert.Equal(0, manager.MonitoredItemCount);
        manager.TrackMonitoredItem(monitoredItem);
        Assert.Equal(1, manager.MonitoredItemCount);

        await manager.DisposeAsync();
        Assert.Equal(
            (Subscriptions: 0, MonitoredItems: 0),
            (Subscriptions: manager.SubscriptionCount, MonitoredItems: manager.MonitoredItemCount));
    }

    [Fact]
    public async Task WhenTheSdkTransfersSubscriptions_ThenAcceptedOnesStayHookedAndARefusedOneIsReplacedByItsClone()
    {
        // Arrange - the SDK hands back an accepted subscription as the same object and a refused one
        // as a clone that already carries the callback.
        var configuration = CreateConfiguration();
        await using var source = CreateClientSource(configuration: configuration);
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await using var manager = CreateManager(source, propertyWriter, configuration, new ConcurrentQueue<Exception>());
        var acceptedSubscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        var refusedSubscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        manager.UpdateTransferredSubscriptions([acceptedSubscription, refusedSubscription]);
        var recreatedSubscription = new Subscription(refusedSubscription, copyEventHandlers: true);

        // Act
        manager.UpdateTransferredSubscriptions([acceptedSubscription, recreatedSubscription]);

        // Assert
        Assert.Equal(2, manager.SubscriptionCount);
        Assert.Contains(acceptedSubscription, manager.Subscriptions);
        Assert.Contains(recreatedSubscription, manager.Subscriptions);
        Assert.DoesNotContain(refusedSubscription, manager.Subscriptions);
        Assert.Single(acceptedSubscription.FastDataChangeCallback!.GetInvocationList());
        Assert.Single(recreatedSubscription.FastDataChangeCallback!.GetInvocationList());
        Assert.Null(refusedSubscription.FastDataChangeCallback);
    }

    [Fact]
    public async Task WhenANotificationIsApplied_ThenTheSubscriptionsApplyLockIsHeld()
    {
        // Arrange - read-after-write registers this lock, so it must be the one notifications apply under.
        var configuration = CreateConfiguration();
        await using var source = CreateClientSource(configuration: configuration);
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await using var manager = CreateManager(source, propertyWriter, configuration, new ConcurrentQueue<Exception>());
        var clientHandle = TrackNameProperty(manager, source);
        await propertyWriter.LoadInitialStateAndResumeAsync(CancellationToken.None);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        var applyLock = manager.GetApplyLock(subscription);
        bool? lockHeldDuringApply = null;
        using var changes = source.RootSubject.Context
            .GetPropertyChangeObservable(System.Reactive.Concurrency.ImmediateScheduler.Instance)
            .Subscribe(_ => lockHeldDuringApply = applyLock.IsHeldByCurrentThread);

        // Act
        manager.OnFastDataChange(subscription, CreateNotification(clientHandle, "value"), []);

        // Assert
        Assert.True(lockHeldDuringApply);
    }

    [Fact]
    public async Task WhenTheServerReportsTheNodeAsUnknown_ThenThePropertyKeepsItsValueAndTheItemIsMarkedForRetry()
    {
        // Arrange
        var configuration = CreateConfiguration();
        await using var source = CreateClientSource(configuration: configuration);
        var root = (TestRoot)source.RootSubject;
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await using var manager = CreateManager(source, propertyWriter, configuration, new ConcurrentQueue<Exception>());
        var monitoredItem = CreateNameItem(root);
        MarkCreated(monitoredItem, revisedSamplingInterval: 0);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(monitoredItem);
        manager.TrackMonitoredItem(monitoredItem);
        manager.TryAddSubscription(subscription);
        await propertyWriter.LoadInitialStateAndResumeAsync(CancellationToken.None);
        manager.OnFastDataChange(subscription, CreateNotification(monitoredItem.ClientHandle, "value"), []);
        var notification = CreateNotification(monitoredItem.ClientHandle, null);
        notification.MonitoredItems[0].Value.StatusCode = new StatusCode(StatusCodes.BadNodeIdUnknown).SetOverflow(true);

        // Act
        manager.OnFastDataChange(subscription, notification, []);
        manager.MarkItemsOfUnknownNodes();

        // Assert
        Assert.Equal("value", root.Name);
        Assert.True(SubscriptionHealthMonitor.IsNodeUnknown(monitoredItem));
    }

    [Fact]
    public async Task WhenTheServerReportsTheNodeAsUnknownBeforeItsCreateResponseArrives_ThenTheHealthCheckCreatesTheItemAgain()
    {
        // Arrange
        var configuration = CreateConfiguration();
        await using var source = CreateClientSource(configuration: configuration);
        await using var sessionManager = new SessionManager(
            source, new SubjectPropertyWriter(source, NullLogger.Instance), configuration,
            source.PollingMetrics, source.ReadAfterWriteMetrics, NullLogger.Instance);
        var monitoredItem = CreateNameItem((TestRoot)source.RootSubject);
        source.Ownership.ClaimSource(((RegisteredSubjectProperty)monitoredItem.Handle!).Reference);
        var notification = CreateNotification(monitoredItem.ClientHandle, null, StatusCodes.BadNodeIdUnknown);
        var createRequestCount = 0;
        var channel = new FakeServerChannel(configuration.ResolvedTelemetryContext);
        channel.BeforeResponseAsync = request =>
        {
            if (request is CreateMonitoredItemsRequest && ++createRequestCount == 1)
            {
                sessionManager.SubscriptionManager.OnFastDataChange(monitoredItem.Subscription!, notification, []);
            }

            return Task.CompletedTask;
        };
        var session = channel.CreateSession();
        sessionManager.SetSession(session);
        await sessionManager.CreateSubscriptionsAsync([monitoredItem], session, CancellationToken.None);

        // Act
        await source.HandleHealthySessionAsync(sessionManager, CancellationToken.None);

        // Assert
        Assert.Equal(2, createRequestCount);
        Assert.False(SubscriptionHealthMonitor.IsUnhealthy(monitoredItem));
    }

    [Fact]
    public async Task WhenAReportedItemWasNotCreated_ThenItKeepsTheErrorOfItsCreation()
    {
        // Arrange
        var configuration = CreateConfiguration();
        await using var source = CreateClientSource(configuration: configuration);
        await using var manager = CreateManager(
            source, new SubjectPropertyWriter(source, NullLogger.Instance), configuration, new ConcurrentQueue<Exception>());
        var monitoredItem = CreateFailedNameItem(source, StatusCodes.BadTooManyMonitoredItems);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(monitoredItem);
        manager.TrackMonitoredItem(monitoredItem);
        manager.TryAddSubscription(subscription);

        // Act
        manager.OnFastDataChange(
            subscription, CreateNotification(monitoredItem.ClientHandle, null, StatusCodes.BadNodeIdUnknown), []);
        manager.MarkItemsOfUnknownNodes();

        // Assert
        Assert.Equal(StatusCodes.BadTooManyMonitoredItems, monitoredItem.Status.Error!.StatusCode);
    }

    [Fact]
    public async Task WhenARecreatedSubscriptionReportsAnUnknownNodeBeforeItIsTracked_ThenTheItemIsMarkedOnceItIs()
    {
        // Arrange
        var configuration = CreateConfiguration();
        await using var source = CreateClientSource(configuration: configuration);
        await using var manager = CreateManager(
            source, new SubjectPropertyWriter(source, NullLogger.Instance), configuration, new ConcurrentQueue<Exception>());
        var monitoredItem = CreateNameItem((TestRoot)source.RootSubject);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(monitoredItem);
        manager.TrackMonitoredItem(monitoredItem);
        manager.TryAddSubscription(subscription);
        var recreatedSubscription = new Subscription(subscription, copyEventHandlers: true);
        var recreatedItem = recreatedSubscription.FindItemByClientHandle(monitoredItem.ClientHandle)!;
        MarkCreated(recreatedItem, revisedSamplingInterval: 0);

        // Act
        manager.OnFastDataChange(
            recreatedSubscription, CreateNotification(recreatedItem.ClientHandle, null, StatusCodes.BadNodeIdUnknown), []);
        manager.MarkItemsOfUnknownNodes();
        manager.UpdateTransferredSubscriptions([recreatedSubscription]);
        manager.MarkItemsOfUnknownNodes();

        // Assert
        Assert.True(SubscriptionHealthMonitor.IsNodeUnknown(recreatedItem));
    }

    [Fact]
    public async Task WhenARecreatedSubscriptionsItemIsNotCreatedYet_ThenItsReadAfterWriteMovesToThatSubscriptionsLock()
    {
        // Arrange - the item can receive notifications under the recreated subscription's lock before the
        // health monitor heals and registers it again.
        var configuration = CreateConfiguration();
        await using var source = CreateClientSource(configuration: configuration);
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await using var readAfterWriteManager = CreateReadAfterWriteManager(source, configuration);
        await using var manager = CreateManager(
            source, propertyWriter, configuration, new ConcurrentQueue<Exception>(), readAfterWriteManager: readAfterWriteManager);
        var root = (TestRoot)source.RootSubject;
        var property = new RegisteredSubject(root).TryGetProperty(nameof(TestRoot.Name))!;
        var nodeId = new NodeId("Name", 2);
        readAfterWriteManager.RegisterProperty(nodeId, property, 0, TimeSpan.FromMinutes(1), new Lock());
        var recreatedSubscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        var item = new MonitoredItem(NullTelemetryContext.Instance)
        {
            StartNodeId = nodeId,
            AttributeId = Opc.Ua.Attributes.Value,
            Handle = property
        };
        recreatedSubscription.AddItem(item);
        manager.TrackMonitoredItem(item);
        var applyLock = manager.GetApplyLock(recreatedSubscription);
        bool? lockHeldDuringApply = null;
        using var changes = source.RootSubject.Context
            .GetPropertyChangeObservable(System.Reactive.Concurrency.ImmediateScheduler.Instance)
            .Subscribe(_ => lockHeldDuringApply = applyLock.IsHeldByCurrentThread);

        // Act
        manager.UpdateTransferredSubscriptions([recreatedSubscription]);
        readAfterWriteManager.OnPropertyWritten(nodeId);
        await readAfterWriteManager.ProcessDueReadsAsync(DateTime.MaxValue);

        // Assert
        Assert.Equal("read", root.Name);
        Assert.True(lockHeldDuringApply);
    }

    [Fact]
    public async Task WhenAnItemOfATrackedSubscriptionIsHealed_ThenReadAfterWriteAppliesUnderThatSubscriptionsLock()
    {
        // Arrange
        var configuration = CreateConfiguration();
        configuration.DefaultSamplingInterval = 0;
        await using var source = CreateClientSource(configuration: configuration);
        await using var readAfterWriteManager = CreateReadAfterWriteManager(source, configuration);
        await using var manager = CreateManager(
            source, new SubjectPropertyWriter(source, NullLogger.Instance), configuration, new ConcurrentQueue<Exception>(),
            readAfterWriteManager: readAfterWriteManager);
        var root = (TestRoot)source.RootSubject;
        var item = CreateNameItem(root);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(item);
        manager.TrackMonitoredItem(item);
        manager.UpdateTransferredSubscriptions([subscription]);
        MarkCreated(item, revisedSamplingInterval: 100);
        var applyLock = manager.GetApplyLock(subscription);
        bool? lockHeldDuringApply = null;
        using var changes = source.RootSubject.Context
            .GetPropertyChangeObservable(System.Reactive.Concurrency.ImmediateScheduler.Instance)
            .Subscribe(_ => lockHeldDuringApply = applyLock.IsHeldByCurrentThread);

        // Act
        manager.RegisterRecoveredItems(subscription);
        readAfterWriteManager.OnPropertyWritten(item.StartNodeId);
        await readAfterWriteManager.ProcessDueReadsAsync(DateTime.MaxValue);

        // Assert
        Assert.Equal("read", root.Name);
        Assert.True(lockHeldDuringApply);
    }

    [Fact]
    public async Task WhenAnItemOfAnUntrackedSubscriptionIsHealed_ThenItIsNotRegistered()
    {
        // Arrange - a heal of a subscription a reconnect has just replaced must not register its lock.
        var configuration = CreateConfiguration();
        configuration.DefaultSamplingInterval = 0;
        await using var source = CreateClientSource(configuration: configuration);
        await using var readAfterWriteManager = CreateReadAfterWriteManager(source, configuration);
        await using var manager = CreateManager(
            source, new SubjectPropertyWriter(source, NullLogger.Instance), configuration, new ConcurrentQueue<Exception>(),
            readAfterWriteManager: readAfterWriteManager);
        var item = CreateNameItem((TestRoot)source.RootSubject);
        var replacedSubscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        replacedSubscription.AddItem(item);
        manager.TrackMonitoredItem(item);
        MarkCreated(item, revisedSamplingInterval: 100);

        // Act
        manager.RegisterRecoveredItems(replacedSubscription);
        readAfterWriteManager.OnPropertyWritten(item.StartNodeId);

        // Assert
        Assert.Equal(0, readAfterWriteManager.PendingReadCount);
    }

    [Fact]
    public async Task WhenASubscriptionIsRegisteredAgainAfterASubjectWasReleased_ThenItsPropertyIsNotRegistered()
    {
        // Arrange - a released property's SDK item stays in the subscription.
        var configuration = CreateConfiguration();
        configuration.DefaultSamplingInterval = 0;
        await using var source = CreateClientSource(configuration: configuration);
        await using var readAfterWriteManager = CreateReadAfterWriteManager(source, configuration);
        await using var manager = CreateManager(
            source, new SubjectPropertyWriter(source, NullLogger.Instance), configuration, new ConcurrentQueue<Exception>(),
            readAfterWriteManager: readAfterWriteManager);
        var item = CreateNameItem((TestRoot)source.RootSubject);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(item);
        manager.TrackMonitoredItem(item);
        manager.UpdateTransferredSubscriptions([subscription]);
        MarkCreated(item, revisedSamplingInterval: 100);
        manager.RemoveItemsForSubject(source.RootSubject);

        // Act
        manager.RegisterRecoveredItems(subscription);
        readAfterWriteManager.OnPropertyWritten(item.StartNodeId);

        // Assert
        Assert.Equal(0, readAfterWriteManager.PendingReadCount);
    }

    [Fact]
    public async Task WhenAnItemFallsBackToPolling_ThenItIsUnregisteredFromReadAfterWrite()
    {
        // Arrange
        var configuration = CreateConfiguration();
        await using var source = CreateClientSource(configuration: configuration);
        await using var readAfterWriteManager = CreateReadAfterWriteManager(source, configuration);
        await using var manager = CreateManager(
            source, new SubjectPropertyWriter(source, NullLogger.Instance), configuration, new ConcurrentQueue<Exception>(),
            applyChangesAsync: static (_, _) => Task.CompletedTask,
            readAfterWriteManager: readAfterWriteManager);
        var item = CreateNameItem((TestRoot)source.RootSubject);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(item);
        readAfterWriteManager.RegisterProperty(item.StartNodeId, (RegisteredSubjectProperty)item.Handle!, 0, TimeSpan.FromMinutes(1), new Lock());

        // Act
        await manager.RemoveAndFallBackToPollingAsync(subscription, [item], [item], CancellationToken.None);
        readAfterWriteManager.OnPropertyWritten(item.StartNodeId);

        // Assert
        Assert.Equal(0, readAfterWriteManager.PendingReadCount);
    }

    [Fact]
    public async Task WhenConversionThrows_ThenSourceReportsExactFailureOnceAndSdkCallbackStillThrows()
    {
        // Arrange
        var error = new InvalidOperationException("conversion failed");
        var configuration = CreateConfiguration();
        configuration.ValueConverter = new ThrowingConverter(error);
        await using var source = CreateClientSource(configuration: configuration);
        var reportedErrors = new ConcurrentQueue<Exception>();
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await using var manager = CreateManager(source, propertyWriter, configuration, reportedErrors);
        var clientHandle = TrackNameProperty(manager, source);
        var notification = CreateNotification(clientHandle, "value");

        // Act & Assert
        var thrown = Assert.Throws<InvalidOperationException>(() =>
            manager.OnFastDataChange(
                new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions()),
                notification,
                []));

        Assert.Same(error, thrown);
        var reported = Assert.Single(reportedErrors);
        Assert.Same(error, reported);
        Assert.Same(error, source.Diagnostics.LastError);

        source.NotifySessionHealthy();
        Assert.Same(error, source.Diagnostics.LastError);
    }

    [Fact]
    public async Task WhenPropertyApplicationThrows_ThenSourceReportsExactFailureOnceAndKeepsItAfterRecovery()
    {
        // Arrange
        var configuration = CreateConfiguration();
        configuration.ValueConverter = new WrongTypeConverter();
        await using var source = CreateClientSource(configuration: configuration);
        var reportedErrors = new ConcurrentQueue<Exception>();
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await using var manager = CreateManager(source, propertyWriter, configuration, reportedErrors);
        var clientHandle = TrackNameProperty(manager, source);

        manager.OnFastDataChange(
            new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions()),
            CreateNotification(clientHandle, "value"),
            []);

        // Act
        await propertyWriter.LoadInitialStateAndResumeAsync(CancellationToken.None);

        // Assert
        var error = Assert.Single(reportedErrors);
        Assert.IsType<InvalidCastException>(error);
        Assert.Same(error, source.Diagnostics.LastError);

        source.NotifySessionHealthy();
        Assert.Same(error, source.Diagnostics.LastError);
    }

    [Fact]
    public async Task WhenDisposalWinsDuringConversion_ThenFailureIsRethrownWithoutReporting()
    {
        // Arrange
        using var converter = new GatedThrowingConverter();
        var configuration = CreateConfiguration();
        configuration.ValueConverter = converter;
        await using var source = CreateClientSource(configuration: configuration);
        var reportedErrors = new ConcurrentQueue<Exception>();
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await using var manager = CreateManager(source, propertyWriter, configuration, reportedErrors);
        var clientHandle = TrackNameProperty(manager, source);

        var callback = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => manager.OnFastDataChange(
            new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions()),
            CreateNotification(clientHandle, "value"),
            []));
        await converter.Entered.Task.WaitAsync(TestTimeouts.Default);

        // Act
        await manager.DisposeAsync();
        converter.Release();

        // Assert
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => callback);
        Assert.Same(converter.Error, thrown);
        Assert.Empty(reportedErrors);
        Assert.Null(source.Diagnostics.LastError);
    }

    [Fact]
    public async Task WhenTheRequestToCreateItemsFails_ThenItThrowsSoTheConnectIsRetriedWithANewSession()
    {
        // Arrange - a request that fails as a whole leaves its items without a status of their own.
        var error = new ServiceResultException(StatusCodes.BadRequestTimeout, "create failed");
        var configuration = CreateConfiguration();
        await using var source = CreateClientSource(configuration: configuration);
        var applyAttempts = 0;
        await using var manager = CreateManager(
            source,
            new SubjectPropertyWriter(source, NullLogger.Instance),
            configuration,
            new ConcurrentQueue<Exception>(),
            (_, _) =>
            {
                applyAttempts++;
                return Task.FromException(error);
            });
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(CreateNameItem((TestRoot)source.RootSubject));

        // Act
        var thrown = await Assert.ThrowsAsync<ServiceResultException>(
            () => manager.ApplyChangesAndFilterFailedMonitoredItemsAsync(subscription, CancellationToken.None));

        // Assert
        Assert.Same(error, thrown);
        Assert.Equal(1, applyAttempts);
    }

    [Fact]
    public async Task WhenTheRequestAfterRemovingAnUnsupportedItemFails_ThenTheConnectFails()
    {
        // Arrange - the first request rejects only the item, the second one fails as a whole.
        var error = new ServiceResultException(StatusCodes.BadRequestTimeout);
        var applyAttempts = 0;
        var configuration = CreateConfiguration();
        await using var source = CreateClientSource(configuration: configuration);
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await using var manager = CreateManager(
            source, propertyWriter, configuration, new ConcurrentQueue<Exception>(),
            (_, _) => ++applyAttempts == 1 ? Task.CompletedTask : Task.FromException(error));
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(CreateFailedNameItem(source, StatusCodes.BadNotSupported));

        // Act
        var thrown = await Assert.ThrowsAsync<ServiceResultException>(
            () => manager.ApplyChangesAndFilterFailedMonitoredItemsAsync(subscription, CancellationToken.None));

        // Assert
        Assert.Same(error, thrown);
        Assert.Equal(2, applyAttempts);
    }

    [Fact]
    public async Task WhenFallbackApplyChangesThrows_ThenSourceReportsExactFailureOnceAndContinues()
    {
        // Arrange
        var error = new InvalidOperationException("fallback apply failed");
        var configuration = CreateConfiguration();
        await using var source = CreateClientSource(configuration: configuration);
        var reportedErrors = new ConcurrentQueue<Exception>();
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await using var manager = CreateManager(
            source,
            propertyWriter,
            configuration,
            reportedErrors,
            (_, _) => Task.FromException(error));

        // Act
        await manager.RemoveAndFallBackToPollingAsync(
            new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions()),
            [],
            [],
            CancellationToken.None);

        // Assert
        var reported = Assert.Single(reportedErrors);
        Assert.Same(error, reported);
        Assert.Same(error, source.Diagnostics.LastError);
    }

    [Fact]
    public async Task WhenFallbackApplyChangesIsCancelledByWorkToken_ThenFailureIsNotReportedAndContinues()
    {
        // Arrange
        using var cancellationTokenSource = new CancellationTokenSource();
        cancellationTokenSource.Cancel();
        var error = new OperationCanceledException(cancellationTokenSource.Token);
        var configuration = CreateConfiguration();
        await using var source = CreateClientSource(configuration: configuration);
        var reportedErrors = new ConcurrentQueue<Exception>();
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await using var manager = CreateManager(
            source,
            propertyWriter,
            configuration,
            reportedErrors,
            (_, _) => Task.FromException(error));

        // Act
        await manager.RemoveAndFallBackToPollingAsync(
            new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions()),
            [],
            [],
            cancellationTokenSource.Token);

        // Assert
        Assert.Empty(reportedErrors);
        Assert.Null(source.Diagnostics.LastError);
    }

    [Fact]
    public async Task WhenDisposalWinsDuringFallbackApplyChanges_ThenFailureIsNotReportedAndContinues()
    {
        // Arrange
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var error = new InvalidOperationException("shutdown fallback apply failed");
        var configuration = CreateConfiguration();
        await using var source = CreateClientSource(configuration: configuration);
        var reportedErrors = new ConcurrentQueue<Exception>();
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await using var manager = CreateManager(
            source,
            propertyWriter,
            configuration,
            reportedErrors,
            async (_, _) =>
            {
                entered.TrySetResult();
                await release.Task;
                throw error;
            });

        var applyChanges = manager.RemoveAndFallBackToPollingAsync(
            new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions()),
            [],
            [],
            CancellationToken.None);
        await entered.Task.WaitAsync(TestTimeouts.Default);

        // Act
        await manager.DisposeAsync();
        release.TrySetResult();
        await applyChanges;

        // Assert
        Assert.Empty(reportedErrors);
        Assert.Null(source.Diagnostics.LastError);
    }

    [Fact]
    public async Task WhenAnItemKeepsFailing_ThenItIsEscalatedToPolling()
    {
        // Arrange
        var configuration = CreateConfiguration();
        await using var source = CreateClientSource(configuration: configuration);
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await using var pollingManager = new PollingManager(
            source, sessionProvider: () => default, propertyWriter, configuration,
            source.PollingMetrics, source.ReportBackgroundError, NullLogger.Instance);
        await using var manager = CreateManager(
            source, propertyWriter, configuration, new ConcurrentQueue<Exception>(), (_, _) => Task.CompletedTask, pollingManager);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        var monitoredItem = CreateFailedNameItem(source, StatusCodes.BadTooManyMonitoredItems);
        subscription.AddItem(monitoredItem);
        manager.TrackMonitoredItem(monitoredItem);
        manager.TryAddSubscription(subscription);

        // Act
        await EscalateAsync(manager, SubscriptionManager.MaxHealAttemptsBeforeEscalation);

        // Assert
        Assert.Equal(1, pollingManager.PollingItemCount);
        Assert.Equal(0, manager.MonitoredItemCount);
        Assert.Empty(subscription.MonitoredItems);
    }

    [Fact]
    public async Task WhenTheSubjectIsDetachedDuringTheEscalation_ThenItsItemIsNotPolled()
    {
        // Arrange - detached the way the source does it, while the escalation awaits the server.
        var configuration = CreateConfiguration();
        await using var source = CreateClientSource(configuration: configuration);
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await using var pollingManager = new PollingManager(
            source, sessionProvider: () => default, propertyWriter, configuration,
            source.PollingMetrics, source.ReportBackgroundError, NullLogger.Instance);
        SubscriptionManager manager = null!;
        await using var createdManager = manager = CreateManager(
            source, propertyWriter, configuration, new ConcurrentQueue<Exception>(), (_, _) =>
            {
                manager.RemoveItemsForSubject(source.RootSubject);
                pollingManager.RemoveItemsForSubject(source.RootSubject);
                return Task.CompletedTask;
            }, pollingManager);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        var monitoredItem = CreateFailedNameItem(source, StatusCodes.BadTooManyMonitoredItems);
        subscription.AddItem(monitoredItem);
        manager.TrackMonitoredItem(monitoredItem);
        manager.TryAddSubscription(subscription);

        // Act
        await EscalateAsync(manager, SubscriptionManager.MaxHealAttemptsBeforeEscalation);

        // Assert
        Assert.Equal(0, pollingManager.PollingItemCount);
    }

    [Fact]
    public async Task WhenTheSubjectIsDetachedBeforeTheEscalation_ThenItsItemIsNotPolled()
    {
        // Arrange
        var configuration = CreateConfiguration();
        await using var source = CreateClientSource(configuration: configuration);
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await using var pollingManager = new PollingManager(
            source, sessionProvider: () => default, propertyWriter, configuration,
            source.PollingMetrics, source.ReportBackgroundError, NullLogger.Instance);
        await using var manager = CreateManager(
            source, propertyWriter, configuration, new ConcurrentQueue<Exception>(), (_, _) => Task.CompletedTask, pollingManager);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        var monitoredItem = CreateFailedNameItem(source, StatusCodes.BadTooManyMonitoredItems);
        subscription.AddItem(monitoredItem);
        manager.TrackMonitoredItem(monitoredItem);
        manager.TryAddSubscription(subscription);

        // Act
        manager.RemoveItemsForSubject(source.RootSubject);
        pollingManager.RemoveItemsForSubject(source.RootSubject);
        await EscalateAsync(manager, SubscriptionManager.MaxHealAttemptsBeforeEscalation);

        // Assert
        Assert.Equal(0, pollingManager.PollingItemCount);
    }

    [Fact]
    public async Task WhenTheNodeOfAnItemIsUnknown_ThenTheItemStaysSubscribedInsteadOfBeingPolled()
    {
        // Arrange
        var configuration = CreateConfiguration();
        await using var source = CreateClientSource(configuration: configuration);
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await using var pollingManager = new PollingManager(
            source, sessionProvider: () => default, propertyWriter, configuration,
            source.PollingMetrics, source.ReportBackgroundError, NullLogger.Instance);
        await using var manager = CreateManager(
            source, propertyWriter, configuration, new ConcurrentQueue<Exception>(), (_, _) => Task.CompletedTask, pollingManager);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        var monitoredItem = CreateFailedNameItem(source, StatusCodes.BadNodeIdUnknown);
        subscription.AddItem(monitoredItem);
        manager.TrackMonitoredItem(monitoredItem);
        manager.TryAddSubscription(subscription);

        // Act
        await manager.ApplyChangesAndFilterFailedMonitoredItemsAsync(subscription, CancellationToken.None);
        await EscalateAsync(manager, SubscriptionManager.MaxHealAttemptsBeforeEscalation + 1);

        // Assert
        Assert.Same(monitoredItem, Assert.Single(subscription.MonitoredItems));
        Assert.Equal(0, pollingManager.PollingItemCount);
    }

    private static async Task EscalateAsync(SubscriptionManager manager, int passes)
    {
        for (var pass = 0; pass < passes; pass++)
        {
            await manager.EscalatePersistentlyFailedItemsAsync(CancellationToken.None);
        }
    }

    private static SubscriptionManager CreateManager(
        OpcUaSubjectClientSource source,
        SubjectPropertyWriter propertyWriter,
        OpcUaClientConfiguration configuration,
        ConcurrentQueue<Exception> reportedErrors,
        Func<Subscription, CancellationToken, Task>? applyChangesAsync = null,
        PollingManager? pollingManager = null,
        ReadAfterWriteManager? readAfterWriteManager = null) =>
        new(
            source,
            propertyWriter,
            pollingManager,
            readAfterWriteManager,
            configuration,
            error =>
            {
                reportedErrors.Enqueue(error);
                source.ReportBackgroundError(error);
            },
            NullLogger.Instance,
            applyChangesAsync);

    private static ReadAfterWriteManager CreateReadAfterWriteManager(
        OpcUaSubjectClientSource source,
        OpcUaClientConfiguration configuration)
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
            .ReturnsAsync(new ReadResponse
            {
                ResponseHeader = new ResponseHeader(),
                Results = [new DataValue { Value = "read", StatusCode = StatusCodes.Good, SourceTimestamp = DateTime.UtcNow.AddMinutes(1) }],
                DiagnosticInfos = []
            });

        return new ReadAfterWriteManager(
            () => (session.Object, CancellationToken.None), source, configuration, new ReadAfterWriteMetrics(), static _ => { }, NullLogger.Instance);
    }

    private static MonitoredItem CreateNameItem(TestRoot root) =>
        new(NullTelemetryContext.Instance)
        {
            StartNodeId = new NodeId("Name", 2),
            AttributeId = Opc.Ua.Attributes.Value,
            Handle = new RegisteredSubject(root).TryGetProperty(nameof(TestRoot.Name))!
        };

    private static void MarkCreated(MonitoredItem item, double revisedSamplingInterval)
    {
        // Setting ServerId makes Status.Id != 0, which flips Created to true. The SDK sets the revised sampling
        // interval only from a server response, so a test has to set it through reflection.
        item.ServerId = 1;
        typeof(MonitoredItemStatus)
            .GetProperty(nameof(MonitoredItemStatus.SamplingInterval))!
            .SetValue(item.Status, revisedSamplingInterval);
    }

    private static MonitoredItem CreateFailedNameItem(OpcUaSubjectClientSource source, uint statusCode)
    {
        var property = new RegisteredSubject((TestRoot)source.RootSubject)
            .TryGetProperty(nameof(TestRoot.Name))!;
        var monitoredItem = new MonitoredItem(NullTelemetryContext.Instance)
        {
            StartNodeId = new NodeId("Name", 2),
            AttributeId = Opc.Ua.Attributes.Value,
            DisplayName = nameof(TestRoot.Name),
            Handle = property
        };
        monitoredItem.SetError(new ServiceResult(statusCode));
        return monitoredItem;
    }

    private static uint TrackNameProperty(SubscriptionManager manager, OpcUaSubjectClientSource source)
    {
        var property = new RegisteredSubject((TestRoot)source.RootSubject)
            .TryGetProperty(nameof(TestRoot.Name))!;
        var monitoredItem = new MonitoredItem(NullTelemetryContext.Instance)
        {
            StartNodeId = new NodeId("Name", 2),
            AttributeId = Opc.Ua.Attributes.Value,
            Handle = property
        };
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(monitoredItem);
        manager.TrackMonitoredItem(monitoredItem);
        return monitoredItem.ClientHandle;
    }

    private static DataChangeNotification CreateNotification(uint clientHandle, object? value, uint statusCode = StatusCodes.Good) =>
        new()
        {
            MonitoredItems =
            [
                new MonitoredItemNotification
                {
                    ClientHandle = clientHandle,
                    Value = new DataValue
                    {
                        Value = value,
                        SourceTimestamp = DateTime.UtcNow,
                        StatusCode = statusCode
                    }
                }
            ],
            DiagnosticInfos = []
        };

    private sealed class ThrowingConverter(Exception error) : OpcUaValueConverter
    {
        public override object? ConvertToPropertyValue(object? nodeValue, RegisteredSubjectProperty property) =>
            throw error;
    }

    private sealed class WrongTypeConverter : OpcUaValueConverter
    {
        public override object? ConvertToPropertyValue(object? nodeValue, RegisteredSubjectProperty property) => 0;
    }

    private sealed class GatedThrowingConverter : OpcUaValueConverter, IDisposable
    {
        private readonly ManualResetEventSlim _release = new(false);

        internal TaskCompletionSource Entered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal InvalidOperationException Error { get; } = new("shutdown conversion failed");

        public override object? ConvertToPropertyValue(object? nodeValue, RegisteredSubjectProperty property)
        {
            Entered.TrySetResult();
            if (!_release.Wait(TestTimeouts.Default))
            {
                throw new TimeoutException("The test did not release the gated converter.");
            }

            throw Error;
        }

        internal void Release() => _release.Set();

        public void Dispose() => _release.Dispose();
    }
}
