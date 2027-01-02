using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Connectors;
using Namotion.Interceptor.OpcUa.Client.ReadAfterWrite;
using Namotion.Interceptor.OpcUa.Client.Polling;
using Namotion.Interceptor.OpcUa.Client.Resilience;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking.Performance;
using Namotion.Interceptor.Tracking.Change;
using Opc.Ua;
using Opc.Ua.Client;

namespace Namotion.Interceptor.OpcUa.Client.Connection;

/// <summary>
/// How a monitored item that failed to (re-)create should be handled, aligned with
/// <see cref="OpcUaStatusCodeClassifier.IsTransientError"/>.
/// </summary>
internal enum FailedMonitoredItemDisposition
{
    /// <summary>Transient failure: leave the item in the subscription so the health monitor retries it.</summary>
    KeepForRetry,

    /// <summary>Node does not support subscriptions: move it to the polling fallback.</summary>
    FallbackToPolling,

    /// <summary>Permanent failure: remove the item; retrying cannot succeed.</summary>
    Drop
}

internal class SubscriptionManager : IAsyncDisposable
{
    private static readonly ObjectPool<List<NotificationUpdate>> ChangesPool
        = new(() => new List<NotificationUpdate>(16));

    private readonly OpcUaSubjectClientSource _source;
    private readonly SubjectPropertyWriter _propertyWriter;
    private readonly PollingManager? _pollingManager;
    private readonly ReadAfterWriteManager? _readAfterWriteManager;
    private readonly OpcUaClientConfiguration _configuration;
    private readonly Action<Exception> _reportError;
    private readonly ILogger _logger;
    private readonly Func<Subscription, CancellationToken, Task> _applyChangesAsync;

    private readonly ConcurrentDictionary<uint, MonitoredItemState> _monitoredItems = new();
    // Keyed by object, not by the server-assigned id: a subscription recreated after a failed transfer
    // is a new object numbering from 1 again, possibly under the same id, while a transferred one keeps
    // its object and its numbering.
    private readonly ConditionalWeakTable<Subscription, SubscriptionApplyState> _applyStates = new();
    // Per subscription, because a subscription the SDK recreates can report before it is tracked, and weak, because
    // nothing reads the reports of a replaced one.
    private readonly ConditionalWeakTable<Subscription, ConcurrentQueue<uint>> _unknownNodeClientHandles = new();
    private readonly ConcurrentDictionary<Subscription, byte> _subscriptions = new();
    private readonly ConcurrentDictionary<uint, int> _healAttempts = new();
    private readonly Lock _trackingMutationLock = new();

    private int _subscriptionCount;
    private int _monitoredItemCount;

    // Consecutive failed heal ticks a retryable item tolerates before it is escalated to polling
    // instead of being retried forever. With polling disabled there is no escalation target, so the
    // item keeps being retried and self-heals once the node recovers.
    internal const int MaxHealAttemptsBeforeEscalation = 3;

    private volatile bool _shuttingDown; // Prevents new callbacks during cleanup

    /// <summary>
    /// Gets the current list of subscriptions (thread-safe collection).
    /// </summary>
    public IReadOnlyCollection<Subscription> Subscriptions => (IReadOnlyCollection<Subscription>)_subscriptions.Keys;

    /// <summary>
    /// Gets how many subscriptions are currently held. Counting through <see cref="Subscriptions"/>
    /// would allocate, because the underlying concurrent dictionary snapshots its keys.
    /// </summary>
    public int SubscriptionCount => Volatile.Read(ref _subscriptionCount);

    /// <summary>
    /// Gets how many monitored items are currently held without locking their backing dictionary.
    /// </summary>
    public int MonitoredItemCount => Volatile.Read(ref _monitoredItemCount);

    /// <summary>
    /// Returns true if any active subscription has stopped receiving publish responses from the server.
    /// </summary>
    public bool HasStoppedPublishing
    {
        get
        {
            foreach (var subscription in _subscriptions.Keys)
            {
                if (subscription.PublishingStopped)
                {
                    return true;
                }
            }

            return false;
        }
    }

    public SubscriptionManager(
        OpcUaSubjectClientSource source,
        SubjectPropertyWriter propertyWriter,
        PollingManager? pollingManager,
        ReadAfterWriteManager? readAfterWriteManager,
        OpcUaClientConfiguration configuration,
        Action<Exception> reportError,
        ILogger logger,
        Func<Subscription, CancellationToken, Task>? applyChangesAsync = null)
    {
        _source = source;
        _propertyWriter = propertyWriter;
        _pollingManager = pollingManager;
        _readAfterWriteManager = readAfterWriteManager;
        _configuration = configuration;
        _reportError = reportError;
        _logger = logger;
        _applyChangesAsync = applyChangesAsync ??
            (static (subscription, cancellationToken) => subscription.ApplyChangesAsync(cancellationToken));
    }

    public async Task CreateBatchedSubscriptionsAsync(
        IReadOnlyList<MonitoredItem> monitoredItems,
        Session session,
        CancellationToken cancellationToken)
    {
        // Clear any existing subscriptions and monitored items from previous session (reconnection scenario).
        // Old subscriptions are orphaned (belong to dead session), so we just need to remove our references.
        foreach (var oldSubscription in _subscriptions.Keys)
        {
            oldSubscription.FastDataChangeCallback -= OnFastDataChange;
        }
        ClearTrackedCollections();
        _healAttempts.Clear();
        // On reconnect, re-attempt every owned property as a real subscription; failed nodes are
        // re-added to polling. Prevents double delivery of an escalated item that later recovers.
        _pollingManager?.Clear();

        // Reset shutdown flag AFTER clearing collections - prevents old callbacks from processing
        // during the window between flag reset and collection clearing (defense-in-depth).
        _shuttingDown = false;

        var itemCount = monitoredItems.Count;
        var maxItemsPerSubscription = _configuration.MaxItemsPerSubscription;
        for (var i = 0; i < itemCount; i += maxItemsPerSubscription)
        {
            var subscription = new Subscription(session.DefaultSubscription)
            {
                PublishingEnabled = true,
                PublishingInterval = _configuration.DefaultPublishingInterval,
                DisableMonitoredItemCache = true, // not needed as we use fast data change callback
                MinLifetimeInterval = 60_000,
                KeepAliveCount = _configuration.SubscriptionKeepAliveCount,
                LifetimeCount = _configuration.SubscriptionLifetimeCount,
                Priority = _configuration.SubscriptionPriority,
                MaxNotificationsPerPublish = _configuration.SubscriptionMaxNotificationsPerPublish,
                RepublishAfterTransfer = true, // Enable SDK's automatic republish of missed messages after transfer
                SequentialPublishing = _configuration.SubscriptionSequentialPublishing,
            };

            if (!session.AddSubscription(subscription))
            {
                throw new InvalidOperationException("Failed to add OPC UA subscription.");
            }

            subscription.FastDataChangeCallback += OnFastDataChange;
            await subscription.CreateAsync(cancellationToken).ConfigureAwait(false);

            var batchEnd = Math.Min(i + maxItemsPerSubscription, itemCount);
            for (var j = i; j < batchEnd; j++)
            {
                var item = monitoredItems[j];
                subscription.AddItem(item);

                // Under the lifecycle lock, so that a detach either released the claim before or untracks the item after.
                _source.RunWhileClaimed(((RegisteredSubjectProperty)item.Handle!).Reference, () => TrackMonitoredItem(item));
            }

            await ApplyChangesAndFilterFailedMonitoredItemsAsync(subscription, cancellationToken).ConfigureAwait(false);

            // Register properties with ReadAfterWriteManager now that we know revised sampling intervals
            RegisterPropertiesWithReadAfterWriteManager(subscription);

            // Add to collection AFTER initialization (temporal separation - health monitor never sees partial state)
            TryAddSubscription(subscription);
        }
    }

    internal void TrackMonitoredItem(MonitoredItem item)
    {
        if (item.Handle is RegisteredSubjectProperty property)
        {
            SetMonitoredItem(item.ClientHandle, property);
        }
    }

    internal void OnFastDataChange(Subscription subscription, DataChangeNotification notification, IList<string> stringTable)
    {
        if (_shuttingDown)
        {
            return;
        }

        var monitoredItemsCount = notification.MonitoredItems.Count;
        if (monitoredItemsCount == 0)
        {
            return;
        }

        var receivedTimestamp = DateTimeOffset.UtcNow;
        var changes = ChangesPool.Rent();

        try
        {
            for (var i = 0; i < monitoredItemsCount; i++)
            {
                var item = notification.MonitoredItems[i];
                if (_monitoredItems.TryGetValue(item.ClientHandle, out var monitoredItem))
                {
                    if (item.Value.StatusCode.CodeBits == StatusCodes.BadNodeIdUnknown)
                    {
                        // Keeps the last value, like a failed read. The item may stay silent even after the node
                        // returned, so the health check creates it again. Not marked here, because processing a create
                        // response that is still pending would reset the error.
                        _unknownNodeClientHandles.GetOrCreateValue(subscription).Enqueue(item.ClientHandle);
                        continue;
                    }

                    changes.Add(new NotificationUpdate(
                        monitoredItem,
                        _configuration.ValueConverter.ConvertToPropertyValue(item.Value.Value, monitoredItem.Property),
                        item.Value.SourceTimestamp));
                }
            }
        }
        catch (Exception error)
        {
            // Return pooled list on exception to prevent pool exhaustion
            changes.Clear();
            ChangesPool.Return(changes);
            ReportErrorIfRunning(error);
            throw;
        }

        if (changes.Count > 0)
        {
            _source.IncomingThroughput.Add(changes.Count);

            var applyState = GetApplyState(subscription);

            // Pool item returned inside callback. Safe because ApplyUpdate never throws:
            // It wraps callback execution in try-catch and only throws on catastrophic failures (lock/memory corruption).
            var state = (manager: this, source: _source, applyState, sequenceNumber: notification.SequenceNumber, receivedTimestamp, changes, logger: _logger);
            _propertyWriter.Write(state, static s =>
            {
                // The ranking and the apply share one lock because the SDK briefly runs two workers for
                // one subscription when it restarts its worker. Taken inside the writer's lock during
                // replay, so nothing may take the writer's lock while holding this one.
                lock (s.applyState.Lock)
                {
                    var stamp = s.applyState.GetStamp(s.sequenceNumber);
                    for (var i = 0; i < s.changes.Count; i++)
                    {
                        var change = s.changes[i];
                        var monitoredItem = change.MonitoredItem;
                        if (stamp != 0)
                        {
                            var lastApplied = Interlocked.Read(ref monitoredItem.LastAppliedStamp);
                            if (SubscriptionApplyState.IsOlder(stamp, lastApplied))
                            {
                                if (s.logger.IsEnabled(LogLevel.Debug))
                                {
                                    s.logger.LogDebug(
                                        "Skipped a stale value for property {PropertyName}: notification message {SequenceNumber} is older than the applied message {LastAppliedSequenceNumber}.",
                                        monitoredItem.Property.Name, s.sequenceNumber, SubscriptionApplyState.GetSequenceNumber(lastApplied));
                                }

                                continue;
                            }
                        }

                        try
                        {
                            monitoredItem.Property.SetValueFromSource(s.source, change.Timestamp, s.receivedTimestamp, change.Value);

                            // Only once the value landed: a rejected value must not outrank a late message
                            // that is still newer than the shown value.
                            if (stamp != 0)
                            {
                                Interlocked.Exchange(ref monitoredItem.LastAppliedStamp, stamp);
                            }
                        }
                        catch (Exception e)
                        {
                            // A change observer can throw after the value was stored, which still counts as applied.
                            if (stamp != 0 && Equals(monitoredItem.Property.GetValue(), change.Value))
                            {
                                Interlocked.Exchange(ref monitoredItem.LastAppliedStamp, stamp);
                            }

                            s.manager.ReportErrorIfRunning(e);
                            s.logger.LogError(e, "Failed to apply change for property {PropertyName}.", monitoredItem.Property.Name);
                        }
                    }
                }

                s.changes.Clear();
                ChangesPool.Return(s.changes);
            });
        }
        else
        {
            ChangesPool.Return(changes);
        }
    }

    /// <summary>
    /// Marks the created items of the nodes the server reported as unknown, for the health monitor to create them again.
    /// Must not run while items are being created.
    /// </summary>
    internal void MarkItemsOfUnknownNodes()
    {
        foreach (var (subscription, _) in _subscriptions)
        {
            if (!_unknownNodeClientHandles.TryGetValue(subscription, out var clientHandles))
            {
                continue;
            }

            while (clientHandles.TryDequeue(out var clientHandle))
            {
                if (subscription.FindItemByClientHandle(clientHandle) is { Created: true } item)
                {
                    item.SetError(new ServiceResult(StatusCodes.BadNodeIdUnknown));
                }
            }
        }
    }

    private SubscriptionApplyState GetApplyState(Subscription subscription) =>
        _applyStates.GetValue(subscription, static _ => new SubscriptionApplyState());

    /// <summary>
    /// Gets the lock under which the notifications of <paramref name="subscription"/> are applied.
    /// </summary>
    internal Lock GetApplyLock(Subscription subscription) => GetApplyState(subscription).Lock;

    private void ReportErrorIfRunning(Exception error, CancellationToken cancellationToken = default)
    {
        if (!_shuttingDown && !cancellationToken.IsCancellationRequested)
        {
            _reportError(error);
        }
    }

    /// <summary>
    /// Replaces the tracked subscriptions with the ones the reconnected session holds. Subscriptions
    /// already tracked are left as they are, new ones are hooked exactly once, and the ones missing
    /// from the new set are unhooked and dropped.
    /// </summary>
    public void UpdateTransferredSubscriptions(IReadOnlyCollection<Subscription> transferredSubscriptions)
    {
        var oldSubscriptions = _subscriptions.Keys;
        List<Subscription>? addedSubscriptions = null;
        foreach (var subscription in transferredSubscriptions)
        {
            if (TryAddSubscription(subscription))
            {
                (addedSubscriptions ??= []).Add(subscription);

                // A subscription the SDK recreated is a clone that already carries the original's
                // callback and may be publishing. Replace it in one write: a plain += would deliver
                // twice, and a -= followed by += leaves the callback null in between, which drops a batch.
                FastDataChangeNotificationEventHandler handler = OnFastDataChange;
                subscription.FastDataChangeCallback = (FastDataChangeNotificationEventHandler?)Delegate.Combine(
                    Delegate.Remove(subscription.FastDataChangeCallback, handler), handler);
            }
        }

        var removedCount = 0;
        foreach (var oldSubscription in oldSubscriptions)
        {
            if (transferredSubscriptions.Contains(oldSubscription))
            {
                continue;
            }

            TryRemoveSubscription(oldSubscription);
            oldSubscription.FastDataChangeCallback -= OnFastDataChange;
            removedCount++;
        }

        // Each added subscription applies its notifications under its own lock, so read-after-write has to take
        // that one. Registered only after the replaced subscriptions are removed, so a heal of a replaced
        // subscription racing this cannot be the last to register (see RegisterRecoveredItems).
        if (addedSubscriptions is not null)
        {
            foreach (var subscription in addedSubscriptions)
            {
                RegisterPropertiesWithReadAfterWriteManager(subscription);
            }
        }

        _logger.LogInformation("Reconnected session holds {Count} subscriptions, dropped {RemovedCount} previous ones.",
            transferredSubscriptions.Count, removedCount);
    }

    /// <summary>
    /// Creates the items of a new subscription and sorts out the ones the server rejected one by one.
    /// </summary>
    /// <exception cref="ServiceResultException">A request itself failed.</exception>
    internal async Task ApplyChangesAndFilterFailedMonitoredItemsAsync(
        Subscription subscription,
        CancellationToken cancellationToken)
    {
        // A failure of the request fails the connect, which is retried with a new session. The server may have created
        // items before the response was lost, and repeating the request in this session would create them twice.
        await _applyChangesAsync(subscription, cancellationToken).ConfigureAwait(false);
        await FilterOutFailedMonitoredItemsAsync(subscription, cancellationToken).ConfigureAwait(false);
    }

    private async Task FilterOutFailedMonitoredItemsAsync(Subscription subscription, CancellationToken cancellationToken)
    {
        List<MonitoredItem>? removedItems = null;
        List<MonitoredItem>? polledItems = null;
        var keptForRetry = 0;

        var pollingEnabled = _configuration.EnablePollingFallback && _pollingManager != null;

        foreach (var monitoredItem in subscription.MonitoredItems)
        {
            if (!SubscriptionHealthMonitor.IsUnhealthy(monitoredItem))
            {
                continue;
            }

            var statusCode = monitoredItem.Status.Error?.StatusCode ?? StatusCodes.Good;

            switch (ClassifyFailedItem(statusCode, pollingEnabled))
            {
                case FailedMonitoredItemDisposition.KeepForRetry:
                    // Keep it in the subscription so the health monitor heals it; removing it here
                    // silently orphaned transiently-failed items.
                    keptForRetry++;
                    _logger.LogWarning("OPC UA monitored item {DisplayName} failed transiently ({Status}); keeping it for the health monitor to retry.",
                        monitoredItem.DisplayName, statusCode);
                    break;

                case FailedMonitoredItemDisposition.FallbackToPolling:
                    removedItems ??= [];
                    removedItems.Add(monitoredItem);
                    polledItems ??= [];
                    polledItems.Add(monitoredItem);
                    _logger.LogWarning("Monitored item {DisplayName} does not support subscriptions ({Status}), falling back to polling",
                        monitoredItem.DisplayName, statusCode);
                    break;

                case FailedMonitoredItemDisposition.Drop:
                    removedItems ??= [];
                    removedItems.Add(monitoredItem);
                    TryRemoveMonitoredItem(monitoredItem.ClientHandle);
                    _logger.LogError("OPC UA monitored item creation failed permanently for {DisplayName} (Handle={Handle}): {Status}",
                        monitoredItem.DisplayName, monitoredItem.ClientHandle, statusCode);
                    break;
            }
        }

        if (removedItems is { Count: > 0 })
        {
            // Applying the removal also creates the items kept for retry, so its failure fails the connect as well.
            await RemoveAndFallBackToPollingAsync(
                subscription, removedItems, polledItems ?? [], cancellationToken, throwOnFailure: true).ConfigureAwait(false);
        }

        if (removedItems?.Count > 0 || keptForRetry > 0)
        {
            _logger.LogWarning(
                "Subscription {SubscriptionId}: removed {Removed} failed monitored items " +
                "({Polled} switched to polling), kept {Kept} for the health monitor to retry.",
                subscription.Id, removedItems?.Count ?? 0, polledItems?.Count ?? 0, keptForRetry);
        }
    }

    /// <summary>
    /// Checks if a status code indicates that subscriptions are not supported for this node.
    /// These items should fall back to polling if enabled.
    /// </summary>
    private static bool IsSubscriptionUnsupported(StatusCode statusCode)
    {
        // BadNotSupported - Server doesn't support subscriptions for this node
        // BadMonitoredItemFilterUnsupported - Filter not supported (data change filter)
        // Note: BadAttributeIdInvalid is a permanent error - polling won't work either, so excluded
        return statusCode == StatusCodes.BadNotSupported ||
               statusCode == StatusCodes.BadMonitoredItemFilterUnsupported;
    }

    /// <summary>
    /// Decides how a failed monitored item should be handled. Transient failures are kept in the
    /// subscription so <see cref="SubscriptionHealthMonitor"/> can heal them (previously they were
    /// dropped, which silently orphaned the item until an unrelated full reconnect).
    /// </summary>
    internal static FailedMonitoredItemDisposition ClassifyFailedItem(StatusCode statusCode, bool pollingEnabled)
    {
        if (IsSubscriptionUnsupported(statusCode))
        {
            return pollingEnabled
                ? FailedMonitoredItemDisposition.FallbackToPolling
                : FailedMonitoredItemDisposition.Drop;
        }

        return OpcUaStatusCodeClassifier.IsTransientError(statusCode)
            ? FailedMonitoredItemDisposition.KeepForRetry
            : FailedMonitoredItemDisposition.Drop;
    }

    /// <summary>
    /// Whether a retryable item that keeps failing should be escalated to polling (its retry bound
    /// was exceeded) rather than kept for the health monitor to retry.
    /// </summary>
    internal static bool ShouldEscalateToPolling(int consecutiveFailures, int maxAttempts)
    {
        return consecutiveFailures >= maxAttempts;
    }

    /// <summary>
    /// Removes the given items from the SDK subscription and applies the change (tolerating an ApplyChanges
    /// failure unless <paramref name="throwOnFailure"/> is set), then hands the polled items to the polling manager.
    /// </summary>
    internal async Task RemoveAndFallBackToPollingAsync(
        Subscription subscription,
        IReadOnlyList<MonitoredItem> toRemove,
        IReadOnlyList<MonitoredItem> toPoll,
        CancellationToken cancellationToken,
        bool throwOnFailure = false)
    {
        foreach (var monitoredItem in toRemove)
        {
            subscription.RemoveItem(monitoredItem);

            // Polled values are applied without the subscription's lock, so read-after-write cannot stay atomic.
            _readAfterWriteManager?.UnregisterProperty(monitoredItem.StartNodeId);
        }

        try
        {
            await _applyChangesAsync(subscription, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!throwOnFailure)
        {
            ReportErrorIfRunning(ex, cancellationToken);
            _logger.LogWarning(ex, "ApplyChanges after removing failed OPC UA monitored items failed. Continuing with the remaining items.");
        }

        if (_pollingManager is not null)
        {
            foreach (var monitoredItem in toPoll)
            {
                // Polled before it is untracked, and only if a detach has not untracked it meanwhile. A detach clears
                // the tracked items first and the polled items second, so it finds the item in at least one of them.
                lock (_trackingMutationLock)
                {
                    if (_monitoredItems.ContainsKey(monitoredItem.ClientHandle))
                    {
                        _pollingManager.AddItem(monitoredItem);
                        TryRemoveMonitoredItem(monitoredItem.ClientHandle);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Escalates a retryable item that keeps failing past <see cref="MaxHealAttemptsBeforeEscalation"/>
    /// to polling instead of retrying forever. Runs only when polling is enabled; reconnect clears the
    /// polling set and re-attempts every item, so escalation is not permanent.
    /// </summary>
    public async Task EscalatePersistentlyFailedItemsAsync(CancellationToken cancellationToken)
    {
        if (!_configuration.EnablePollingFallback || _pollingManager is null)
        {
            return;
        }

        foreach (var subscription in _subscriptions.Keys)
        {
            List<MonitoredItem>? toEscalate = null;

            foreach (var monitoredItem in subscription.MonitoredItems)
            {
                if (!SubscriptionHealthMonitor.IsUnhealthy(monitoredItem))
                {
                    if (!_healAttempts.IsEmpty)
                    {
                        _healAttempts.TryRemove(monitoredItem.ClientHandle, out _); // recovered: reset
                    }
                    continue;
                }

                // An unknown node cannot be polled either, so it stays subscribed until the server has it.
                if (!SubscriptionHealthMonitor.IsRetryable(monitoredItem) ||
                    SubscriptionHealthMonitor.IsNodeUnknown(monitoredItem))
                {
                    // A runtime transition to permanent-bad is left in the subscription until reconnect,
                    // but drop any heal counter so the map only tracks items that can be escalated.
                    if (!_healAttempts.IsEmpty)
                    {
                        _healAttempts.TryRemove(monitoredItem.ClientHandle, out _);
                    }
                    continue;
                }

                var attempts = _healAttempts.AddOrUpdate(monitoredItem.ClientHandle, 1, static (_, current) => current + 1);

                if (ShouldEscalateToPolling(attempts, MaxHealAttemptsBeforeEscalation))
                {
                    (toEscalate ??= []).Add(monitoredItem);
                }
            }

            if (toEscalate is not { Count: > 0 })
            {
                continue;
            }

            foreach (var monitoredItem in toEscalate)
            {
                _healAttempts.TryRemove(monitoredItem.ClientHandle, out _);
            }

            await RemoveAndFallBackToPollingAsync(subscription, toEscalate, toEscalate, cancellationToken).ConfigureAwait(false);

            _logger.LogWarning(
                "Escalated {Count} persistently-failing monitored items to polling in subscription {SubscriptionId} after {Max} retries.",
                toEscalate.Count, subscription.Id, MaxHealAttemptsBeforeEscalation);
        }
    }

    /// <summary>
    /// Removes monitored items for a detached subject. Idempotent.
    /// Note: OPC UA subscription items remain on server until session ends.
    /// This just cleans up local tracking to avoid memory leaks.
    /// </summary>
    public void RemoveItemsForSubject(IInterceptorSubject subject)
    {
        foreach (var kvp in _monitoredItems)
        {
            if (kvp.Value.Property.Reference.Subject == subject)
            {
                TryRemoveMonitoredItem(kvp.Key);
                _healAttempts.TryRemove(kvp.Key, out _);
            }
        }
    }

    /// <summary>
    /// Registers the items of a tracked subscription with ReadAfterWriteManager after the health monitor
    /// healed some of them. Does nothing for a subscription that is no longer tracked.
    /// </summary>
    internal void RegisterRecoveredItems(Subscription subscription)
    {
        // Checked and registered under the tracking lock: a reconnect removes a replaced subscription under it
        // before registering its replacement, so a heal of the replaced one cannot register its lock last.
        lock (_trackingMutationLock)
        {
            if (_subscriptions.ContainsKey(subscription))
            {
                RegisterPropertiesWithReadAfterWriteManager(subscription);
            }
        }
    }

    /// <summary>
    /// Registers all successfully created monitored items with ReadAfterWriteManager.
    /// Called once the revised sampling intervals are known.
    /// </summary>
    private void RegisterPropertiesWithReadAfterWriteManager(Subscription subscription)
    {
        if (_readAfterWriteManager is null)
        {
            return;
        }

        // Under the tracking lock, so that a detach, which untracks first, unregisters what is registered here.
        lock (_trackingMutationLock)
        {
            var applyLock = GetApplyLock(subscription);
            foreach (var item in subscription.MonitoredItems)
            {
                // A released property's SDK item stays in the subscription; only the tracked ones are registered.
                if (item.Handle is not RegisteredSubjectProperty property || !_monitoredItems.ContainsKey(item.ClientHandle))
                {
                    continue;
                }

                if (item.Status?.Created == true)
                {
                    var requestedInterval = GetRequestedSamplingInterval(property);
                    var revisedInterval = TimeSpan.FromMilliseconds(item.Status.SamplingInterval);
                    _readAfterWriteManager.RegisterProperty(item.StartNodeId, property, requestedInterval, revisedInterval, applyLock);
                }
                else
                {
                    // Not created yet: an earlier registration moves to the lock this item's notifications will use
                    // rather than being dropped. The health monitor registers it again once it heals the item.
                    _readAfterWriteManager.UpdateApplyLock(item.StartNodeId, applyLock);
                }
            }
        }
    }

    /// <summary>
    /// Gets the requested sampling interval for a property from the mapper or configuration default.
    /// </summary>
    private int? GetRequestedSamplingInterval(RegisteredSubjectProperty property)
    {
        if (_configuration.Mapper.TryGetMapping(property, _source.RootSubject, out var mapping) &&
            mapping.SamplingInterval.HasValue)
        {
            return mapping.SamplingInterval;
        }

        return _configuration.DefaultSamplingInterval;
    }

    internal bool TryAddSubscription(Subscription subscription)
    {
        lock (_trackingMutationLock)
        {
            if (!_subscriptions.TryAdd(subscription, 0))
            {
                return false;
            }

            Volatile.Write(ref _subscriptionCount, _subscriptionCount + 1);
            return true;
        }
    }

    private void TryRemoveSubscription(Subscription subscription)
    {
        lock (_trackingMutationLock)
        {
            if (_subscriptions.TryRemove(subscription, out _))
            {
                Volatile.Write(ref _subscriptionCount, _subscriptionCount - 1);
            }
        }
    }

    private void SetMonitoredItem(uint clientHandle, RegisteredSubjectProperty property)
    {
        lock (_trackingMutationLock)
        {
            var monitoredItem = new MonitoredItemState(property);
            if (_monitoredItems.TryAdd(clientHandle, monitoredItem))
            {
                Volatile.Write(ref _monitoredItemCount, _monitoredItemCount + 1);
            }
            else
            {
                _monitoredItems[clientHandle] = monitoredItem;
            }
        }
    }

    private void TryRemoveMonitoredItem(uint clientHandle)
    {
        lock (_trackingMutationLock)
        {
            if (_monitoredItems.TryRemove(clientHandle, out _))
            {
                Volatile.Write(ref _monitoredItemCount, _monitoredItemCount - 1);
            }
        }
    }

    private void ClearTrackedCollections()
    {
        lock (_trackingMutationLock)
        {
            _subscriptions.Clear();
            _monitoredItems.Clear();
            Volatile.Write(ref _subscriptionCount, 0);
            Volatile.Write(ref _monitoredItemCount, 0);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _shuttingDown = true;

        var subscriptions = _subscriptions.Keys.ToArray();
        ClearTrackedCollections();

        foreach (var subscription in subscriptions)
        {
            subscription.FastDataChangeCallback -= OnFastDataChange;
        }

        // Use session.RemoveSubscriptionsAsync instead of subscription.DeleteAsync
        // to also remove subscriptions from session.m_subscriptions. DeleteAsync alone
        // only deletes on the server but does not remove from the session's internal list,
        // keeping the entire Subscription object graph alive until session disposal.
        if (subscriptions.Length > 0)
        {
            var session = subscriptions[0].Session;
            if (session != null)
            {
                var disposalTimeout = _configuration.SessionDisposalTimeout;
                try
                {
                    await session.RemoveSubscriptionsAsync(subscriptions, default)
                        .WaitAsync(disposalTimeout).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to remove subscriptions during disposal.");
                }
            }
        }
    }

    private readonly struct NotificationUpdate(MonitoredItemState monitoredItem, object? value, DateTimeOffset timestamp)
    {
        public readonly MonitoredItemState MonitoredItem = monitoredItem;
        public readonly object? Value = value;
        public readonly DateTimeOffset Timestamp = timestamp;
    }

    private sealed class MonitoredItemState(RegisteredSubjectProperty property)
    {
        public RegisteredSubjectProperty Property { get; } = property;

        /// <summary>
        /// The stamp of the last message applied to this item, 0 before the first. Read and written with
        /// <see cref="Interlocked"/>.
        /// </summary>
        // Interlocked rather than the subscription's lock alone: a replaced subscription's late callback
        // writes it under its own lock.
        public ulong LastAppliedStamp;
    }

    /// <summary>
    /// Ranks the notification messages of one subscription object. A stamp packs a 24-bit epoch that
    /// identifies the object into the high bits and the message's sequence number, extended past the
    /// 32-bit wrap, into the low 40 bits, which last about 2^40 messages per subscription object.
    /// </summary>
    private sealed class SubscriptionApplyState
    {
        private const int SequenceBits = 40;
        private const ulong SequenceMask = (1UL << SequenceBits) - 1;

        private static int _lastEpoch;

        private readonly ulong _epoch = ((ulong)(uint)Interlocked.Increment(ref _lastEpoch) & 0xFF_FFFF) << SequenceBits;
        private ulong _highestSequenceNumber;

        public Lock Lock { get; } = new();

        /// <summary>
        /// Whether <paramref name="stamp"/> belongs to an older message of the same subscription object than
        /// <paramref name="lastApplied"/>. A stamp of another subscription object ranks against nothing.
        /// </summary>
        public static bool IsOlder(ulong stamp, ulong lastApplied) =>
            (stamp & ~SequenceMask) == (lastApplied & ~SequenceMask) && stamp < lastApplied;

        public static uint GetSequenceNumber(ulong stamp) => (uint)(stamp & SequenceMask);

        /// <summary>
        /// Returns the stamp for a message, or 0 for an unnumbered one. Must be called under <see cref="Lock"/>.
        /// </summary>
        public ulong GetStamp(uint sequenceNumber)
        {
            if (sequenceNumber == 0)
            {
                return 0;
            }

            // Extended relative to the highest number seen rather than per item, so an item that stays
            // unchanged for more than half the 32-bit range is not ranked against a wrapped number. Starts
            // one wrap in, so a message older than the first one seen still maps above 0.
            var extended = _highestSequenceNumber == 0
                ? (1UL << 32) + sequenceNumber
                : (ulong)((long)_highestSequenceNumber + (int)(sequenceNumber - (uint)_highestSequenceNumber));

            if (extended > _highestSequenceNumber)
            {
                _highestSequenceNumber = extended;
            }

            return _epoch | (extended & SequenceMask);
        }
    }
}
