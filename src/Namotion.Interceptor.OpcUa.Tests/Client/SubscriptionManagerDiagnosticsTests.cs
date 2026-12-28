using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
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
    public async Task WhenPrimaryApplyChangesThrows_ThenSourceReportsExactFailureOnceAndFallsBack()
    {
        // Arrange
        var error = new ServiceResultException(StatusCodes.BadUnexpectedError, "primary apply failed");
        var configuration = CreateConfiguration();
        await using var source = CreateClientSource(configuration: configuration);
        var reportedErrors = new ConcurrentQueue<Exception>();
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await using var pollingManager = CreatePollingManager(source, propertyWriter, configuration);
        var applyAttempts = 0;
        await using var manager = CreateManager(
            source,
            propertyWriter,
            configuration,
            reportedErrors,
            (_, _) => Interlocked.Increment(ref applyAttempts) == 1
                ? Task.FromException(error)
                : Task.CompletedTask,
            pollingManager);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        var monitoredItem = CreateFailedNameItem(source, StatusCodes.BadNotSupported);
        subscription.AddItem(monitoredItem);
        manager.TrackMonitoredItem(monitoredItem);

        // Act
        await manager.ApplyChangesAndFilterFailedMonitoredItemsAsync(subscription, CancellationToken.None);

        // Assert
        var reported = Assert.Single(reportedErrors);
        Assert.Same(error, reported);
        Assert.Same(error, source.Diagnostics.LastError);
        Assert.Equal(2, applyAttempts);
        Assert.Empty(subscription.MonitoredItems);
        Assert.Equal(1, pollingManager.PollingItemCount);
    }

    [Fact]
    public async Task WhenTheSubjectOfAnItemKeptForRetryIsDetached_ThenTheItemIsNotEscalatedToPolling()
    {
        // Arrange
        var configuration = CreateConfiguration();
        await using var source = CreateClientSource(configuration: configuration);
        var reportedErrors = new ConcurrentQueue<Exception>();
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await using var pollingManager = CreatePollingManager(source, propertyWriter, configuration);
        await using var manager = CreateManager(
            source, propertyWriter, configuration, reportedErrors, (_, _) => Task.CompletedTask, pollingManager);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        // A failure that would be escalated if the item were still tracked.
        var monitoredItem = CreateFailedNameItem(source, StatusCodes.BadTooManyMonitoredItems);
        subscription.AddItem(monitoredItem);
        manager.TrackMonitoredItem(monitoredItem);
        manager.TryAddSubscription(subscription);
        await manager.ApplyChangesAndFilterFailedMonitoredItemsAsync(subscription, CancellationToken.None);

        // Act - detached as the client source detaches a subject.
        manager.RemoveItemsForSubject(source.RootSubject);
        for (var attempt = 0; attempt < SubscriptionManager.MaxHealAttemptsBeforeEscalation; attempt++)
        {
            await manager.EscalatePersistentlyFailedItemsAsync(CancellationToken.None);
        }

        // Assert
        Assert.Equal(0, pollingManager.PollingItemCount);
    }

    [Fact]
    public async Task WhenTheSubjectIsDetachedWhileItsItemIsEscalated_ThenTheItemIsNotPolled()
    {
        // Arrange
        Action? onApplyChanges = null;
        var (source, manager, pollingManager, _, _) = await CreateEscalationSetupAsync(
            StatusCodes.BadTooManyMonitoredItems, () => onApplyChanges?.Invoke());
        await using var _ = source;
        await using var __ = manager;
        await using var ___ = pollingManager;
        for (var attempt = 0; attempt < SubscriptionManager.MaxHealAttemptsBeforeEscalation - 1; attempt++)
        {
            await manager.EscalatePersistentlyFailedItemsAsync(CancellationToken.None);
        }

        // Detached as the client source detaches a subject, during the ApplyChanges that removes the escalated item
        // from its subscription: after the item was claimed and before it is handed to polling.
        onApplyChanges = () => manager.RemoveItemsForSubject(source.RootSubject);

        // Act
        await manager.EscalatePersistentlyFailedItemsAsync(CancellationToken.None);

        // Assert
        Assert.Equal(0, pollingManager.PollingItemCount);
    }

    [Fact]
    public async Task WhenAnotherSubjectIsDetachedWhileAnItemIsEscalated_ThenTheItemIsPolled()
    {
        // Arrange
        Action? onApplyChanges = null;
        var (source, manager, pollingManager, _, _) = await CreateEscalationSetupAsync(
            StatusCodes.BadTooManyMonitoredItems, () => onApplyChanges?.Invoke());
        await using var _ = source;
        await using var __ = manager;
        await using var ___ = pollingManager;
        var otherSubject = new TestRoot(source.RootSubject.Context);
        for (var attempt = 0; attempt < SubscriptionManager.MaxHealAttemptsBeforeEscalation - 1; attempt++)
        {
            await manager.EscalatePersistentlyFailedItemsAsync(CancellationToken.None);
        }

        onApplyChanges = () => manager.RemoveItemsForSubject(otherSubject);

        // Act
        await manager.EscalatePersistentlyFailedItemsAsync(CancellationToken.None);

        // Assert
        Assert.Equal(1, pollingManager.PollingItemCount);
    }

    [Fact]
    public async Task WhenASubjectIsDetached_ThenItsPolledItemsAreRemovedToo()
    {
        // Arrange - the creation filter moved the item to polling.
        var (source, manager, pollingManager, _, _) = await CreateEscalationSetupAsync(StatusCodes.BadNotSupported);
        await using var _ = source;
        await using var __ = manager;
        await using var ___ = pollingManager;
        var pollingItemCountBeforeDetach = pollingManager.PollingItemCount;

        // Act
        manager.RemoveItemsForSubject(source.RootSubject);

        // Assert
        Assert.Equal(1, pollingItemCountBeforeDetach);
        Assert.Equal(0, pollingManager.PollingItemCount);
    }

    [Fact]
    public async Task WhenTheEscalationThrows_ThenItReleasesEveryClaim()
    {
        // Arrange
        var configuration = CreateConfiguration();
        await using var source = CreateClientSource(configuration: configuration);
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await using var pollingManager = CreatePollingManager(source, propertyWriter, configuration);
        var logger = new ThrowWhenArmedLogger();
        var failApplyChanges = false;
        await using var manager = CreateManager(
            source,
            propertyWriter,
            configuration,
            new ConcurrentQueue<Exception>(),
            (_, _) => failApplyChanges
                ? Task.FromException(new ServiceResultException(StatusCodes.BadTimeout))
                : Task.CompletedTask,
            pollingManager,
            logger: logger);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        var monitoredItem = CreateFailedNameItem(source, StatusCodes.BadTooManyMonitoredItems);
        subscription.AddItem(monitoredItem);
        manager.TrackMonitoredItem(monitoredItem);
        manager.TryAddSubscription(subscription);
        await manager.ApplyChangesAndFilterFailedMonitoredItemsAsync(subscription, CancellationToken.None);
        for (var attempt = 0; attempt < SubscriptionManager.MaxHealAttemptsBeforeEscalation - 1; attempt++)
        {
            await manager.EscalatePersistentlyFailedItemsAsync(CancellationToken.None);
        }

        // The warning about the failed ApplyChanges throws after the item was claimed.
        failApplyChanges = true;
        logger.IsArmed = true;

        // Act
        await Assert.ThrowsAsync<InvalidOperationException>(() => manager.EscalatePersistentlyFailedItemsAsync(CancellationToken.None));

        // Assert
        Assert.Equal(0, manager.EscalatingItemCount);
        Assert.Equal(0, pollingManager.PollingItemCount);
    }

    [Fact]
    public async Task WhenAnItemsNodeIsUnknown_ThenItStaysSubscribedAndIsNeverEscalatedToPolling()
    {
        // Arrange
        var (source, manager, pollingManager, subscription, monitoredItem) = await CreateEscalationSetupAsync(StatusCodes.BadNodeIdUnknown);
        await using var _ = source;
        await using var __ = manager;
        await using var ___ = pollingManager;

        // Act - well past the bound: a read fails for an unknown node just as a subscription does.
        for (var attempt = 0; attempt < SubscriptionManager.MaxHealAttemptsBeforeEscalation * 2; attempt++)
        {
            await manager.EscalatePersistentlyFailedItemsAsync(CancellationToken.None);
        }

        // Assert
        Assert.Equal(0, pollingManager.PollingItemCount);
        Assert.Contains(monitoredItem, subscription.MonitoredItems);
    }

    [Fact]
    public async Task WhenAnExistingNodeKeepsFailingToSubscribe_ThenItIsEscalatedToPollingAtTheBound()
    {
        // Arrange
        var (source, manager, pollingManager, subscription, monitoredItem) = await CreateEscalationSetupAsync(StatusCodes.BadTooManyMonitoredItems);
        await using var _ = source;
        await using var __ = manager;
        await using var ___ = pollingManager;

        // Act
        for (var attempt = 0; attempt < SubscriptionManager.MaxHealAttemptsBeforeEscalation; attempt++)
        {
            await manager.EscalatePersistentlyFailedItemsAsync(CancellationToken.None);
        }

        // Assert
        Assert.Equal(1, pollingManager.PollingItemCount);
        Assert.DoesNotContain(monitoredItem, subscription.MonitoredItems);
    }

    [Fact]
    public async Task WhenAnUnknownNodeAppearsAndThenFailsToSubscribe_ThenItGetsEveryRetryBeforeEscalation()
    {
        // Arrange
        var (source, manager, pollingManager, _, monitoredItem) = await CreateEscalationSetupAsync(StatusCodes.BadNodeIdUnknown);
        await using var _ = source;
        await using var __ = manager;
        await using var ___ = pollingManager;
        for (var attempt = 0; attempt < SubscriptionManager.MaxHealAttemptsBeforeEscalation; attempt++)
        {
            await manager.EscalatePersistentlyFailedItemsAsync(CancellationToken.None);
        }

        // Act
        monitoredItem.SetError(new ServiceResult(StatusCodes.BadTooManyMonitoredItems));
        for (var attempt = 0; attempt < SubscriptionManager.MaxHealAttemptsBeforeEscalation - 1; attempt++)
        {
            await manager.EscalatePersistentlyFailedItemsAsync(CancellationToken.None);
        }

        var countBeforeTheLastRetry = pollingManager.PollingItemCount;
        await manager.EscalatePersistentlyFailedItemsAsync(CancellationToken.None);

        // Assert
        Assert.Equal(0, countBeforeTheLastRetry);
        Assert.Equal(1, pollingManager.PollingItemCount);
    }

    [Fact]
    public async Task WhenAnItemFailsToSubscribeThenItsNodeIsUnknownThenItFailsAgain_ThenItGetsEveryRetryBeforeEscalation()
    {
        // Arrange - two retries spent, then the node is unknown for a while.
        var (source, manager, pollingManager, _, monitoredItem) = await CreateEscalationSetupAsync(StatusCodes.BadTooManyMonitoredItems);
        await using var _ = source;
        await using var __ = manager;
        await using var ___ = pollingManager;
        for (var attempt = 0; attempt < SubscriptionManager.MaxHealAttemptsBeforeEscalation - 1; attempt++)
        {
            await manager.EscalatePersistentlyFailedItemsAsync(CancellationToken.None);
        }

        monitoredItem.SetError(new ServiceResult(StatusCodes.BadNodeIdUnknown));
        await manager.EscalatePersistentlyFailedItemsAsync(CancellationToken.None);

        // Act
        monitoredItem.SetError(new ServiceResult(StatusCodes.BadTooManyMonitoredItems));
        for (var attempt = 0; attempt < SubscriptionManager.MaxHealAttemptsBeforeEscalation - 1; attempt++)
        {
            await manager.EscalatePersistentlyFailedItemsAsync(CancellationToken.None);
        }

        var countBeforeTheLastRetry = pollingManager.PollingItemCount;
        await manager.EscalatePersistentlyFailedItemsAsync(CancellationToken.None);

        // Assert
        Assert.Equal(0, countBeforeTheLastRetry);
        Assert.Equal(1, pollingManager.PollingItemCount);
    }

    [Fact]
    public async Task WhenApplyChangesThrowsForTheWholeBatch_ThenItemsWithoutAnErrorAreKeptForRetry()
    {
        // Arrange - an item the batch failure left not created and without a status of its own.
        var configuration = CreateConfiguration();
        configuration.EnablePollingFallback = false;
        await using var source = CreateClientSource(configuration: configuration);
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await using var manager = CreateManager(
            source,
            propertyWriter,
            configuration,
            new ConcurrentQueue<Exception>(),
            static (_, _) => Task.FromException(new ServiceResultException(StatusCodes.BadServerHalted, "halted")));
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        var monitoredItem = CreateFailedNameItem(source, StatusCodes.Good);
        subscription.AddItem(monitoredItem);
        manager.TrackMonitoredItem(monitoredItem);

        // Act
        await manager.ApplyChangesAndFilterFailedMonitoredItemsAsync(subscription, CancellationToken.None);

        // Assert
        Assert.Contains(monitoredItem, subscription.MonitoredItems);
        Assert.True(manager.IsTracked(monitoredItem));
    }

    [Fact]
    public async Task WhenApplyChangesKeepsThrowingForTheWholeBatch_ThenAnItemWithoutAStatusIsNeverEscalatedToPolling()
    {
        // Arrange
        var configuration = CreateConfiguration();
        await using var source = CreateClientSource(configuration: configuration);
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await using var pollingManager = CreatePollingManager(source, propertyWriter, configuration);
        Func<Subscription, CancellationToken, Task> applyChangesAsync = static (_, _) =>
            Task.FromException(new ServiceResultException(StatusCodes.BadServerHalted, "halted"));
        await using var manager = CreateManager(
            source, propertyWriter, configuration, new ConcurrentQueue<Exception>(), applyChangesAsync, pollingManager);
        var healthMonitor = new SubscriptionHealthMonitor(
            NullLogger.Instance, static _ => { }, configuration.SubscriptionHealthCheckInterval, applyChangesAsync);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        var monitoredItem = CreateFailedNameItem(source, StatusCodes.Good);
        subscription.AddItem(monitoredItem);
        manager.TrackMonitoredItem(monitoredItem);
        manager.TryAddSubscription(subscription);
        await manager.ApplyChangesAndFilterFailedMonitoredItemsAsync(subscription, CancellationToken.None);

        // Act - every heal throws as well, so the item never gets a status of its own.
        for (var check = 0; check < SubscriptionManager.MaxHealAttemptsBeforeEscalation; check++)
        {
            await healthMonitor.CheckAndHealSubscriptionsAsync(
                [subscription], manager.IsTracked, manager.RegisterRecoveredItems, CancellationToken.None);
            await manager.EscalatePersistentlyFailedItemsAsync(CancellationToken.None);
        }

        // Assert
        Assert.Equal(0, pollingManager.PollingItemCount);
        Assert.Contains(monitoredItem, subscription.MonitoredItems);
    }

    [Theory]
    [InlineData(StatusCodes.BadNotSupported)]
    [InlineData(StatusCodes.BadMonitoredItemFilterUnsupported)]
    public async Task WhenAnUnknownNodeAppearsWithoutSupportForSubscriptions_ThenItIsEscalatedToPollingAtOnce(uint statusCode)
    {
        // Arrange
        var (source, manager, pollingManager, subscription, monitoredItem) = await CreateEscalationSetupAsync(StatusCodes.BadNodeIdUnknown);
        await using var _ = source;
        await using var __ = manager;
        await using var ___ = pollingManager;
        await manager.EscalatePersistentlyFailedItemsAsync(CancellationToken.None);

        // Act - as the creation filter does for an item that reports it at once.
        monitoredItem.SetError(new ServiceResult(statusCode));
        await manager.EscalatePersistentlyFailedItemsAsync(CancellationToken.None);

        // Assert
        Assert.Equal(1, pollingManager.PollingItemCount);
        Assert.DoesNotContain(monitoredItem, subscription.MonitoredItems);
    }

    [Theory]
    [InlineData(StatusCodes.BadNotSupported)]
    [InlineData(StatusCodes.BadMonitoredItemFilterUnsupported)]
    public async Task WhenPollingIsDisabledAndAnUnknownNodeAppearsWithoutSupportForSubscriptions_ThenItsItemIsRemovedOnce(uint statusCode)
    {
        // Arrange
        var configuration = CreateConfiguration();
        configuration.EnablePollingFallback = false;
        await using var source = CreateClientSource(configuration: configuration);
        var logger = new RecordingLogger();
        await using var manager = CreateManager(
            source,
            new SubjectPropertyWriter(source, NullLogger.Instance),
            configuration,
            new ConcurrentQueue<Exception>(),
            static (_, _) => Task.CompletedTask,
            logger: logger);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        var monitoredItem = CreateFailedNameItem(source, StatusCodes.BadNodeIdUnknown);
        subscription.AddItem(monitoredItem);
        manager.TrackMonitoredItem(monitoredItem);
        manager.TryAddSubscription(subscription);
        await manager.ApplyChangesAndFilterFailedMonitoredItemsAsync(subscription, CancellationToken.None);

        // Act - as the creation filter does for an item that reports it at once.
        monitoredItem.SetError(new ServiceResult(statusCode));
        await manager.EscalatePersistentlyFailedItemsAsync(CancellationToken.None);
        await manager.EscalatePersistentlyFailedItemsAsync(CancellationToken.None);

        // Assert
        Assert.DoesNotContain(monitoredItem, subscription.MonitoredItems);
        Assert.False(manager.IsTracked(monitoredItem));
        Assert.Equal(0, manager.MonitoredItemCount);
        Assert.Single(logger.Errors, message => message.Contains("does not support subscriptions", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenTheRemovalOfFailedItemsCreatesAnItemKeptForRetry_ThenTheItemCountsAsCreated()
    {
        // Arrange - one node does not support subscriptions, the other is created only at the second request, which the
        // removal of the first one sends.
        var configuration = CreateConfiguration();
        configuration.EnableReadAfterWrite = false;
        await using var source = CreateClientSource(configuration: configuration);
        var channel = new FakeServerChannel(configuration.ResolvedTelemetryContext);
        channel.GetMonitoredItemStatus = item =>
            item.ItemToMonitor.NodeId == new NodeId("Unsupported", 2) ? StatusCodes.BadNotSupported :
            channel.Count<CreateMonitoredItemsRequest>() == 1 ? StatusCodes.BadTooManyMonitoredItems :
            StatusCodes.Good;
        var (sessionManager, _) = ConnectToFakeServer(source, configuration, channel);
        await using var _ = sessionManager;
        var subject = new RegisteredSubject((TestRoot)source.RootSubject);
        MonitoredItem[] monitoredItems =
        [
            CreateItem(subject.TryGetProperty(nameof(TestRoot.Name))!, "Unsupported"),
            CreateItem(subject.TryGetProperty(nameof(TestRoot.Number_Unit))!, "Created")
        ];

        // Act
        var result = await sessionManager.SubscriptionManager.CreateBatchedSubscriptionsAsync(
            monitoredItems, sessionManager.CurrentSession!, CancellationToken.None);

        // Assert
        Assert.Equal(2, channel.Count<CreateMonitoredItemsRequest>());
        Assert.Equal((Created: 1, KeptForRetry: 0), result);
        Assert.Equal(1, sessionManager.PollingManager!.PollingItemCount);

        static MonitoredItem CreateItem(RegisteredSubjectProperty property, string nodeName) =>
            new(NullTelemetryContext.Instance)
            {
                StartNodeId = new NodeId(nodeName, 2),
                AttributeId = Opc.Ua.Attributes.Value,
                DisplayName = nodeName,
                Handle = property
            };
    }

    [Fact]
    public async Task WhenTwoPropertiesOfOneNodeAreEscalated_ThenBothArePolled()
    {
        // Arrange
        var configuration = CreateConfiguration();
        await using var source = CreateClientSource(configuration: configuration);
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await using var pollingManager = CreatePollingManager(source, propertyWriter, configuration);
        await using var manager = CreateManager(
            source, propertyWriter, configuration, new ConcurrentQueue<Exception>(), static (_, _) => Task.CompletedTask, pollingManager);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        foreach (var propertyName in new[] { nameof(TestRoot.Name), nameof(TestRoot.Number_Unit) })
        {
            var monitoredItem = CreateFailedItem(source, propertyName, "Shared", StatusCodes.BadTooManyMonitoredItems);
            subscription.AddItem(monitoredItem);
            manager.TrackMonitoredItem(monitoredItem);
        }

        manager.TryAddSubscription(subscription);
        await manager.ApplyChangesAndFilterFailedMonitoredItemsAsync(subscription, CancellationToken.None);

        // Act
        for (var attempt = 0; attempt < SubscriptionManager.MaxHealAttemptsBeforeEscalation; attempt++)
        {
            await manager.EscalatePersistentlyFailedItemsAsync(CancellationToken.None);
        }

        // Assert
        Assert.Equal(2, pollingManager.PollingItemCount);
        Assert.Empty(subscription.MonitoredItems);
    }

    [Fact]
    public async Task WhenTheEscalationsApplyChangesCreatesAnotherItem_ThenThatItemIsRegisteredForReadAfterWrite()
    {
        // Arrange
        var configuration = CreateConfiguration();
        configuration.DefaultSamplingInterval = 0;
        await using var source = CreateClientSource(configuration: configuration);
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        await using var pollingManager = CreatePollingManager(source, propertyWriter, configuration);
        await using var readAfterWriteManager = CreateReadAfterWriteManager(source, configuration);
        var escalatedItem = CreateFailedItem(source, nameof(TestRoot.Number_Unit), "Unit", StatusCodes.BadTooManyMonitoredItems);
        var createdItem = CreateFailedItem(source, nameof(TestRoot.Name), "Name", StatusCodes.BadNodeIdUnknown);
        var createOnApplyChanges = false;
        await using var manager = CreateManager(
            source,
            propertyWriter,
            configuration,
            new ConcurrentQueue<Exception>(),
            (_, _) =>
            {
                if (createOnApplyChanges)
                {
                    MarkCreated(createdItem, revisedSamplingInterval: 100);
                    createdItem.SetError(ServiceResult.Good);
                }

                return Task.CompletedTask;
            },
            pollingManager,
            readAfterWriteManager);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(escalatedItem);
        subscription.AddItem(createdItem);
        manager.TrackMonitoredItem(escalatedItem);
        manager.TrackMonitoredItem(createdItem);
        manager.TryAddSubscription(subscription);
        await manager.ApplyChangesAndFilterFailedMonitoredItemsAsync(subscription, CancellationToken.None);
        for (var attempt = 0; attempt < SubscriptionManager.MaxHealAttemptsBeforeEscalation - 1; attempt++)
        {
            await manager.EscalatePersistentlyFailedItemsAsync(CancellationToken.None);
        }

        // Act - the ApplyChanges that removes the escalated item creates the other one.
        createOnApplyChanges = true;
        await manager.EscalatePersistentlyFailedItemsAsync(CancellationToken.None);
        readAfterWriteManager.OnPropertyWritten(createdItem.StartNodeId);
        await readAfterWriteManager.ProcessDueReadsAsync(DateTime.MaxValue);

        // Assert
        Assert.Equal(1, pollingManager.PollingItemCount);
        Assert.Equal("read", ((TestRoot)source.RootSubject).Name);
    }

    [Fact]
    public async Task WhenManyItemsAreKeptForRetry_ThenOneWarningIsLoggedForTheSubscription()
    {
        // Arrange
        var configuration = CreateConfiguration();
        await using var source = CreateClientSource(configuration: configuration);
        var logger = new RecordingLogger();
        await using var manager = CreateManager(
            source,
            new SubjectPropertyWriter(source, NullLogger.Instance),
            configuration,
            new ConcurrentQueue<Exception>(),
            static (_, _) => Task.CompletedTask,
            logger: logger);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        foreach (var propertyName in new[] { nameof(TestRoot.Name), nameof(TestRoot.Number_Unit), nameof(TestRoot.Connected) })
        {
            var monitoredItem = CreateFailedItem(source, propertyName, propertyName, StatusCodes.BadNodeIdUnknown);
            subscription.AddItem(monitoredItem);
            manager.TrackMonitoredItem(monitoredItem);
        }

        // Act
        await manager.ApplyChangesAndFilterFailedMonitoredItemsAsync(subscription, CancellationToken.None);

        // Assert
        var warning = Assert.Single(logger.Warnings);
        Assert.Contains("kept 3", warning, StringComparison.Ordinal);
        Assert.Equal(3, logger.Entries.Count(entry => entry.Level == LogLevel.Debug && entry.Message.Contains("BadNodeIdUnknown", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task WhenAnItemIsKeptWithoutAStatus_ThenItsLogEntrySaysTheWholeRequestFailed()
    {
        // Arrange
        var configuration = CreateConfiguration();
        await using var source = CreateClientSource(configuration: configuration);
        var logger = new RecordingLogger();
        await using var manager = CreateManager(
            source,
            new SubjectPropertyWriter(source, NullLogger.Instance),
            configuration,
            new ConcurrentQueue<Exception>(),
            static (_, _) => Task.FromException(new ServiceResultException(StatusCodes.BadServerHalted, "halted")),
            logger: logger);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        var monitoredItem = CreateFailedNameItem(source, StatusCodes.Good);
        subscription.AddItem(monitoredItem);
        manager.TrackMonitoredItem(monitoredItem);

        // Act
        await manager.ApplyChangesAndFilterFailedMonitoredItemsAsync(subscription, CancellationToken.None);

        // Assert
        var entry = Assert.Single(logger.Entries, entry => entry.Message.StartsWith("OPC UA monitored item Name", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Debug, entry.Level);
        Assert.Contains("whole", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Good", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenPrimaryApplyChangesTokenIsCancelled_ThenFailureIsNotReportedAndFilteringContinues()
    {
        // Arrange
        using var cancellationTokenSource = new CancellationTokenSource();
        cancellationTokenSource.Cancel();
        var error = new ServiceResultException(StatusCodes.BadRequestCancelledByClient, "cancelled primary apply failed");
        var configuration = CreateConfiguration();
        configuration.EnablePollingFallback = false;
        await using var source = CreateClientSource(configuration: configuration);
        var reportedErrors = new ConcurrentQueue<Exception>();
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        var applyAttempts = 0;
        await using var manager = CreateManager(
            source,
            propertyWriter,
            configuration,
            reportedErrors,
            (_, _) => Interlocked.Increment(ref applyAttempts) == 1
                ? Task.FromException(error)
                : Task.CompletedTask);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(CreateFailedNameItem(source, StatusCodes.BadAttributeIdInvalid));

        // Act
        await manager.ApplyChangesAndFilterFailedMonitoredItemsAsync(subscription, cancellationTokenSource.Token);

        // Assert
        Assert.Empty(reportedErrors);
        Assert.Null(source.Diagnostics.LastError);
        Assert.Equal(2, applyAttempts);
        Assert.Empty(subscription.MonitoredItems);
    }

    [Fact]
    public async Task WhenDisposalWinsDuringPrimaryApplyChanges_ThenFailureIsNotReportedAndFilteringContinues()
    {
        // Arrange
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var error = new ServiceResultException(StatusCodes.BadSessionClosed, "shutdown primary apply failed");
        var configuration = CreateConfiguration();
        configuration.EnablePollingFallback = false;
        await using var source = CreateClientSource(configuration: configuration);
        var reportedErrors = new ConcurrentQueue<Exception>();
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        var applyAttempts = 0;
        await using var manager = CreateManager(
            source,
            propertyWriter,
            configuration,
            reportedErrors,
            async (_, _) =>
            {
                if (Interlocked.Increment(ref applyAttempts) == 1)
                {
                    entered.TrySetResult();
                    await release.Task;
                    throw error;
                }
            });
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(CreateFailedNameItem(source, StatusCodes.BadAttributeIdInvalid));

        var applyChanges = manager.ApplyChangesAndFilterFailedMonitoredItemsAsync(
            subscription,
            CancellationToken.None);
        await entered.Task.WaitAsync(TestTimeouts.Default);

        // Act
        await manager.DisposeAsync();
        release.TrySetResult();
        await applyChanges;

        // Assert
        Assert.Empty(reportedErrors);
        Assert.Null(source.Diagnostics.LastError);
        Assert.Equal(2, applyAttempts);
        Assert.Empty(subscription.MonitoredItems);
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

    private static SubscriptionManager CreateManager(
        OpcUaSubjectClientSource source,
        SubjectPropertyWriter propertyWriter,
        OpcUaClientConfiguration configuration,
        ConcurrentQueue<Exception> reportedErrors,
        Func<Subscription, CancellationToken, Task>? applyChangesAsync = null,
        PollingManager? pollingManager = null,
        ReadAfterWriteManager? readAfterWriteManager = null,
        ILogger? logger = null) =>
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
            logger ?? NullLogger.Instance,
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

    /// <summary>
    /// A subscription manager with polling enabled that tracks one subscription holding one failed Name item, already
    /// sorted by the creation filter.
    /// </summary>
    /// <param name="statusCode">The status the item failed with.</param>
    /// <param name="onApplyChanges">Called at every ApplyChanges of the manager, including the one of the creation filter.</param>
    private static async Task<(OpcUaSubjectClientSource Source, SubscriptionManager Manager, PollingManager PollingManager,
        Subscription Subscription, MonitoredItem MonitoredItem)> CreateEscalationSetupAsync(
            uint statusCode, Action? onApplyChanges = null)
    {
        var configuration = CreateConfiguration();
        var source = CreateClientSource(configuration: configuration);
        var propertyWriter = new SubjectPropertyWriter(source, NullLogger.Instance);
        var pollingManager = CreatePollingManager(source, propertyWriter, configuration);
        var manager = CreateManager(
            source,
            propertyWriter,
            configuration,
            new ConcurrentQueue<Exception>(),
            (_, _) =>
            {
                onApplyChanges?.Invoke();
                return Task.CompletedTask;
            },
            pollingManager);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        var monitoredItem = CreateFailedNameItem(source, statusCode);
        subscription.AddItem(monitoredItem);
        manager.TrackMonitoredItem(monitoredItem);
        manager.TryAddSubscription(subscription);
        await manager.ApplyChangesAndFilterFailedMonitoredItemsAsync(subscription, CancellationToken.None);
        return (source, manager, pollingManager, subscription, monitoredItem);
    }

    private static PollingManager CreatePollingManager(
        OpcUaSubjectClientSource source, SubjectPropertyWriter propertyWriter, OpcUaClientConfiguration configuration)
        => new(
            source,
            sessionProvider: () => default,
            propertyWriter,
            configuration,
            source.PollingMetrics,
            source.ReportBackgroundError,
            NullLogger.Instance);

    private static MonitoredItem CreateFailedNameItem(OpcUaSubjectClientSource source, uint statusCode) =>
        CreateFailedItem(source, nameof(TestRoot.Name), "Name", statusCode);

    private static MonitoredItem CreateFailedItem(OpcUaSubjectClientSource source, string propertyName, string nodeName, uint statusCode)
    {
        var property = new RegisteredSubject((TestRoot)source.RootSubject)
            .TryGetProperty(propertyName)!;
        var monitoredItem = new MonitoredItem(NullTelemetryContext.Instance)
        {
            StartNodeId = new NodeId(nodeName, 2),
            AttributeId = Opc.Ua.Attributes.Value,
            DisplayName = propertyName,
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

    private static DataChangeNotification CreateNotification(uint clientHandle, object value) =>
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
                        StatusCode = StatusCodes.Good
                    }
                }
            ],
            DiagnosticInfos = []
        };

    private sealed class ThrowWhenArmedLogger : ILogger
    {
        public bool IsArmed { get; set; }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsArmed && logLevel == LogLevel.Warning)
            {
                throw new InvalidOperationException("The logger failed.");
            }
        }
    }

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
