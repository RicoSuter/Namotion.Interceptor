using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Connectors;
using Namotion.Interceptor.Connectors.Resilience;
using Namotion.Interceptor.OpcUa.Client.Connection;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking.Change;
using Opc.Ua;
using Opc.Ua.Client;

namespace Namotion.Interceptor.OpcUa.Client.Polling;

/// <summary>
/// Polling fallback for nodes that don't support subscriptions. Circuit breaker prevents resource exhaustion.
/// Thread-safe. Start() is idempotent. Values reset on reconnection (some data loss during disconnection is expected).
/// A node mapped to several properties is read once per poll and its value written to each of them.
/// </summary>
internal sealed class PollingManager : IAsyncDisposable
{
    private readonly OpcUaSubjectClientSource _source;
    private readonly ILogger _logger;
    private readonly Func<(ISession? Session, CancellationToken Lifetime)> _sessionProvider;
    private readonly SubjectPropertyWriter _propertyWriter;
    private readonly OpcUaClientConfiguration _configuration;
    private readonly CircuitBreaker _circuitBreaker;
    private readonly PollingMetrics _metrics;
    private readonly Action<Exception> _reportError;

    // One entry per node. Entries are replaced, never mutated: the poll loop updates an entry's value with a
    // compare-and-swap outside the lock, and every change of its properties goes through the lock and a
    // compare-and-swap as well, so neither overwrites the other.
    private readonly ConcurrentDictionary<NodeId, PollingItem> _pollingItems = new();
    private readonly Lock _pollingItemsMutationLock = new();
    private readonly PeriodicTimer _timer;
    private readonly CancellationTokenSource _cts = new();
    private readonly Lock _startLock = new();

    private Task? _pollingTask;
    private ISession? _lastKnownSession;
    private int _pollingItemCount;
    private int _disposed;

    public PollingManager(OpcUaSubjectClientSource source,
        Func<(ISession? Session, CancellationToken Lifetime)> sessionProvider,
        SubjectPropertyWriter propertyWriter,
        OpcUaClientConfiguration configuration,
        PollingMetrics metrics,
        Action<Exception> reportError,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(sessionProvider);
        ArgumentNullException.ThrowIfNull(propertyWriter);
        ArgumentNullException.ThrowIfNull(metrics);
        ArgumentNullException.ThrowIfNull(reportError);

        _source = source;
        _logger = logger;
        _sessionProvider = sessionProvider;
        _propertyWriter = propertyWriter;
        _configuration = configuration;
        _metrics = metrics;
        _reportError = reportError;

        _circuitBreaker = new CircuitBreaker(configuration.PollingCircuitBreakerThreshold, configuration.PollingCircuitBreakerCooldown);
        _timer = new PeriodicTimer(configuration.PollingInterval);
    }

    /// <summary>
    /// Gets the number of properties currently being polled.
    /// </summary>
    public int PollingItemCount => Volatile.Read(ref _pollingItemCount);

    /// <summary>
    /// Gets whether the circuit breaker is currently open (polling suspended due to persistent failures).
    /// </summary>
    public bool IsCircuitOpen => _circuitBreaker.IsOpen;

    /// <summary>
    /// Gets whether the polling manager is currently running.
    /// Returns false if disposed or if the polling task has completed/faulted.
    /// </summary>
    public bool IsRunning
    {
        get
        {
            if (Volatile.Read(ref _disposed) == 1)
                return false;

            var task = Volatile.Read(ref _pollingTask);
            return task is not null && !task.IsCompleted;
        }
    }

    /// <summary>
    /// Starts the polling loop in the background.
    /// Idempotent - safe to call multiple times (subsequent calls are ignored).
    /// </summary>
    /// <exception cref="ObjectDisposedException">Thrown if already disposed</exception>
    public void Start()
    {
        lock (_startLock)
        {
            // Check disposal inside lock to prevent race with Dispose()
            if (Volatile.Read(ref _disposed) == 1)
                throw new ObjectDisposedException(nameof(PollingManager));

            if (Volatile.Read(ref _pollingTask) != null)
            {
                _logger.LogDebug("Polling manager already started, ignoring duplicate start request");
                return;
            }

            var task = Task.Run(async () => await PollLoopAsync(_cts.Token));
            Volatile.Write(ref _pollingTask, task); // Ensure task assignment is visible to all threads
        }

        _logger.LogDebug("OPC UA polling manager started with interval {Interval}ms", _configuration.PollingInterval.TotalMilliseconds);
    }

    /// <summary>
    /// Adds the property of a monitored item to polling fallback. Idempotent.
    /// Called when subscription creation fails for this item.
    /// </summary>
    public void AddItem(MonitoredItem monitoredItem)
    {
        var nodeId = monitoredItem.StartNodeId;
        if (monitoredItem.Handle is not RegisteredSubjectProperty property)
        {
            _logger.LogWarning("Cannot add item {NodeId} to polling - invalid handle", nodeId);
            return;
        }

        lock (_pollingItemsMutationLock)
        {
            if (Volatile.Read(ref _disposed) == 1)
            {
                return;
            }

            if (_pollingItems.TryGetValue(nodeId, out var pollingItem))
            {
                if (IndexOf(pollingItem.Properties, property) >= 0)
                {
                    return;
                }

                // Clearing the last value makes the next poll write the node's value to the added property too, as it
                // does after a session change.
                ReplaceUnderLock(nodeId, pollingItem, static (item, property) =>
                    item with { Properties = item.Properties.Add(property), LastValue = null }, property);
            }
            else
            {
                _pollingItems[nodeId] = new PollingItem(nodeId, [property], LastValue: null);
            }

            Volatile.Write(ref _pollingItemCount, _pollingItemCount + 1);
        }

        _logger.LogInformation("Added property {PropertyName} of node {NodeId} to polling fallback", property.Name, nodeId);
    }

    /// <summary>
    /// Removes the property that <see cref="AddItem"/> added for <paramref name="monitoredItem"/>, if it is still
    /// polled. Another property of the same node stays polled. Idempotent.
    /// </summary>
    public void RemoveItem(MonitoredItem monitoredItem)
    {
        if (monitoredItem.Handle is not RegisteredSubjectProperty property)
        {
            return;
        }

        var nodeId = monitoredItem.StartNodeId;
        lock (_pollingItemsMutationLock)
        {
            if (_pollingItems.TryGetValue(nodeId, out var pollingItem))
            {
                RemovePropertiesUnderLock(nodeId, pollingItem, static (candidate, property) =>
                    candidate.Reference == property.Reference, property);
            }
        }
    }

    /// <summary>
    /// Removes the polled properties of a detached subject. Idempotent.
    /// </summary>
    public void RemoveItemsForSubject(IInterceptorSubject subject)
    {
        lock (_pollingItemsMutationLock)
        {
            foreach (var (nodeId, pollingItem) in _pollingItems)
            {
                RemovePropertiesUnderLock(nodeId, pollingItem, static (candidate, subject) =>
                    candidate.Reference.Subject == subject, subject);
            }
        }
    }

    /// <summary>
    /// Removes all polled items so a subscription (re)creation re-attempts every owned property;
    /// nodes that fail again are re-added. Prevents double delivery of a recovered escalated item.
    /// </summary>
    public void Clear()
    {
        ClearPollingItems();
    }

    private async Task PollLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                while (await _timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
                {
                    await PollItemsAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Normal shutdown
                return;
            }
            catch (Exception ex)
            {
                ReportErrorIfRunning(ex, cancellationToken);
                _logger.LogError(ex, "Fatal error in polling loop. Restarting after delay...");

                // Wait before restarting to avoid tight failure loop
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    /// <summary>
    /// Polls every item once. Called by the polling loop; calls must not overlap.
    /// </summary>
    internal async Task PollItemsAsync(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _disposed) == 1)
        {
            return;
        }

        if (_pollingItems.IsEmpty)
        {
            return;
        }

        // Check circuit breaker
        if (!_circuitBreaker.ShouldAttempt())
        {
            var remaining = _circuitBreaker.GetCooldownRemaining();
            _logger.LogDebug("Circuit breaker is open, skipping poll (cooldown: {Remaining}s remaining)",
                (int)remaining.TotalSeconds);
            return;
        }

        var (session, sessionLifetime) = _sessionProvider();
        if (session is null || !session.Connected)
        {
            _logger.LogDebug("No active session available for polling (null: {IsNull}, connected: {Connected})",
                session is null, session?.Connected);
            Volatile.Write(ref _lastKnownSession, null);
            return;
        }

        // Detect session change (reconnection)
        var lastSession = Volatile.Read(ref _lastKnownSession);
        if (!ReferenceEquals(lastSession, session))
        {
            _logger.LogInformation("Session change detected, resetting polled item values and circuit breaker");
            ResetPolledValues();
            _circuitBreaker.Reset();
        }
        Volatile.Write(ref _lastKnownSession, session);

        var startTime = DateTimeOffset.UtcNow;
        var pollSucceeded = false;
        var pollCancelled = false;

        try
        {
            // Get snapshot of items to poll
            var itemsToRead = _pollingItems.Values.ToArray();

            // Each batch is one read, so it may not exceed the server's read limit.
            var batchLimit = OpcUaValueReader.GetNodesPerRead(session, _configuration.PollingBatchSize);

            // Stops once the session is no longer current: its remaining batches would fail at once, and the next
            // poll detects the session change and reads every item again.
            for (int i = 0; i < itemsToRead.Length && !sessionLifetime.IsCancellationRequested; i += batchLimit)
            {
                var batchSize = Math.Min(batchLimit, itemsToRead.Length - i);
                var batch = new ArraySegment<PollingItem>(itemsToRead, i, batchSize);
                await ReadBatchAsync(session, sessionLifetime, batch, cancellationToken).ConfigureAwait(false);
            }

            // An ended session is neither a failure nor a slow poll: the next poll reads every item on the new session.
            pollCancelled = sessionLifetime.IsCancellationRequested;
            pollSucceeded = !pollCancelled;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            pollCancelled = true;
            throw;
        }
        catch (Exception ex)
        {
            ReportErrorIfRunning(ex, cancellationToken);
            _logger.LogError(ex, "Error polling items");
            pollSucceeded = false;
        }
        finally
        {
            // Update circuit breaker
            if (pollSucceeded)
            {
                _circuitBreaker.RecordSuccess();
            }
            else if (!pollCancelled && _circuitBreaker.RecordFailure())
            {
                _metrics.RecordCircuitBreakerTrip();
                _logger.LogError("Circuit breaker opened after consecutive failures. Polling suspended temporarily.");
            }

            // Detect slow polls that exceed the polling interval
            var duration = DateTimeOffset.UtcNow - startTime;
            if (!pollCancelled && duration > _configuration.PollingInterval)
            {
                _metrics.RecordSlowPoll();
                _logger.LogWarning("Slow poll detected: polling took {Duration}ms, which exceeds interval of {Interval}ms. Consider increasing polling interval or batch size.",
                    duration.TotalMilliseconds, _configuration.PollingInterval.TotalMilliseconds);
            }
        }
    }

    private void ResetPolledValues()
    {
        // Clear cached values on session change to force re-notification
        // Take snapshot to avoid TOCTOU issues with concurrent modifications
        // Use TryUpdate to handle concurrent removal safely (matching pattern in ProcessValueChange)
        foreach (var item in _pollingItems.Values.ToArray())
        {
            _pollingItems.TryUpdate(item.NodeId, item with { LastValue = null, FailedStatusCode = 0 }, item);
            // If TryUpdate fails, item was removed or modified concurrently - skip silently
        }
    }

    private static bool ValuesAreEqual(object? a, object? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a == null || b == null) return false;

        // Handle arrays using StructuralComparisons (avoids boxing for primitive arrays)
        if (a is Array arrayA && b is Array arrayB)
        {
            return StructuralComparisons.StructuralEqualityComparer.Equals(arrayA, arrayB);
        }

        return Equals(a, b);
    }

    private async Task ReadBatchAsync(ISession session, CancellationToken sessionLifetime, ArraySegment<PollingItem> batch, CancellationToken cancellationToken)
    {
        try
        {
            // Build read request - pre-size to avoid resizing
            var nodesToRead = new ReadValueIdCollection(batch.Count);
            foreach (var item in batch)
            {
                nodesToRead.Add(new ReadValueId
                {
                    NodeId = item.NodeId,
                    AttributeId = Opc.Ua.Attributes.Value
                });
            }

            var results = await OpcUaValueReader.ReadAsync(
                session, sessionLifetime, nodesToRead, TimestampsToReturn.Both, cancellationToken).ConfigureAwait(false);

            // Process results - count metrics per item for accurate monitoring
            for (var i = 0; i < results.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var dataValue = results[i];
                var pollingItem = batch[i];

                if (StatusCode.IsGood(dataValue.StatusCode))
                {
                    _metrics.RecordRead();
                    if (pollingItem.FailedStatusCode != 0)
                    {
                        var recovered = pollingItem with { FailedStatusCode = 0 };
                        if (_pollingItems.TryUpdate(pollingItem.NodeId, recovered, pollingItem))
                        {
                            pollingItem = recovered;
                        }
                    }

                    ProcessValueChange(pollingItem, dataValue, DateTimeOffset.UtcNow);
                }
                else if (StatusCode.IsBad(dataValue.StatusCode))
                {
                    _metrics.RecordFailedRead();

                    // A warning per new failure, not per poll: a node the server no longer has fails every poll.
                    var statusCode = dataValue.StatusCode.Code;
                    if (statusCode != pollingItem.FailedStatusCode &&
                        _pollingItems.TryUpdate(pollingItem.NodeId, pollingItem with { FailedStatusCode = statusCode }, pollingItem))
                    {
                        _logger.LogWarning("Polling read failed for {NodeId}: {Status}",
                            pollingItem.NodeId, dataValue.StatusCode);
                    }
                    else if (_logger.IsEnabled(LogLevel.Debug))
                    {
                        _logger.LogDebug("Polling read failed again for {NodeId}: {Status}",
                            pollingItem.NodeId, dataValue.StatusCode);
                    }
                }
            }
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (Exception ex) when (sessionLifetime.IsCancellationRequested && ex is not OpcUaResponseMismatchException)
        {
            _logger.LogDebug(ex, "Skipped a batch of {Count} polled items because its session is no longer current.", batch.Count);
        }
        catch (Exception ex)
        {
            ReportErrorIfRunning(ex, cancellationToken);

            // Batch-level failure - count all items in batch as failed
            for (var i = 0; i < batch.Count; i++)
            {
                _metrics.RecordFailedRead();
            }
            _logger.LogError(ex, "Failed to read batch of {Count} polled items", batch.Count);
        }
    }

    private void ProcessValueChange(PollingItem pollingItem, DataValue dataValue, DateTimeOffset receivedTimestamp)
    {
        var newValue = dataValue.Value;
        var oldValue = pollingItem.LastValue;

        // Only notify on actual change (same as subscription behavior)
        if (!ValuesAreEqual(newValue, oldValue))
        {
            // Update cached value atomically - only if item still exists and hasn't changed
            // This prevents resurrection of items removed between snapshot and processing
            var updatedItem = pollingItem with { LastValue = newValue };

            if (!_pollingItems.TryUpdate(pollingItem.NodeId, updatedItem, pollingItem))
            {
                // Item was removed or modified concurrently - skip notification
                _logger.LogTrace("Skipping update for concurrently modified/removed item {NodeId}", pollingItem.NodeId);
                return;
            }

            var state = (source: _source, manager: this, properties: pollingItem.Properties, value: newValue,
                converter: _configuration.ValueConverter, timestamp: (DateTimeOffset)dataValue.SourceTimestamp,
                receivedTimestamp, logger: _logger);
            _propertyWriter.Write(state, static s =>
            {
                foreach (var property in s.properties)
                {
                    try
                    {
                        var value = s.converter.ConvertToPropertyValue(s.value, property);
                        property.SetValueFromSource(s.source, s.timestamp, s.receivedTimestamp, value);
                    }
                    catch (Exception e)
                    {
                        s.manager.ReportErrorIfRunning(e);
                        s.logger.LogError(e, "Failed to apply polled value change for {Path}", property.Name);
                    }
                }
            });

            _metrics.RecordValueChange();
            _source.IncomingThroughput.Add(pollingItem.Properties.Length);

            _logger.LogTrace("Polled value changed for {NodeId}: {OldValue} -> {NewValue}",
                pollingItem.NodeId, oldValue, newValue);
        }
    }

    private void ReportErrorIfRunning(Exception error, CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _disposed) == 0 &&
            !_cts.IsCancellationRequested &&
            !cancellationToken.IsCancellationRequested)
        {
            _reportError(error);
        }
    }

    private static int IndexOf(ImmutableArray<RegisteredSubjectProperty> properties, RegisteredSubjectProperty property)
    {
        for (var i = 0; i < properties.Length; i++)
        {
            if (properties[i].Reference == property.Reference)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Removes the properties of an entry that match, and the entry once it has none left. Must be called under
    /// <see cref="_pollingItemsMutationLock"/>.
    /// </summary>
    private void RemovePropertiesUnderLock<TState>(
        NodeId nodeId, PollingItem pollingItem, Func<RegisteredSubjectProperty, TState, bool> match, TState state)
    {
        var properties = pollingItem.Properties;
        var remaining = properties.RemoveAll(property => match(property, state));
        var removedCount = properties.Length - remaining.Length;
        if (removedCount == 0)
        {
            return;
        }

        if (remaining.IsEmpty)
        {
            // Only the poll loop changes an entry outside the lock, and only its value, so retrying with the current
            // entry converges.
            while (!_pollingItems.TryRemove(new KeyValuePair<NodeId, PollingItem>(nodeId, pollingItem)))
            {
                pollingItem = _pollingItems[nodeId];
            }
        }
        else
        {
            ReplaceUnderLock(nodeId, pollingItem, static (item, remaining) => item with { Properties = remaining }, remaining);
        }

        Volatile.Write(ref _pollingItemCount, _pollingItemCount - removedCount);
    }

    /// <summary>
    /// Replaces an entry with the result of <paramref name="update"/>, retrying when the poll loop changed its value
    /// meanwhile. Must be called under <see cref="_pollingItemsMutationLock"/>.
    /// </summary>
    private void ReplaceUnderLock<TState>(NodeId nodeId, PollingItem pollingItem, Func<PollingItem, TState, PollingItem> update, TState state)
    {
        while (!_pollingItems.TryUpdate(nodeId, update(pollingItem, state), pollingItem))
        {
            pollingItem = _pollingItems[nodeId];
        }
    }

    private void ClearPollingItems()
    {
        lock (_pollingItemsMutationLock)
        {
            _pollingItems.Clear();
            Volatile.Write(ref _pollingItemCount, 0);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
            return;

        _logger.LogDebug("Disposing OPC UA polling manager (Total reads: {TotalReads}, Failed: {FailedReads}, Value changes: {ValueChanges}, Slow polls: {SlowPolls}, Circuit breaker trips: {Trips})",
            _metrics.TotalReads, _metrics.FailedReads, _metrics.ValueChanges, _metrics.SlowPolls, _metrics.CircuitBreakerTrips);

        // Cancel work and stop timer
        await _cts.CancelAsync();
        _timer.Dispose();

        // Wait for polling task to complete asynchronously (with timeout)
        try
        {
            if (_pollingTask != null)
            {
                await _pollingTask.WaitAsync(_configuration.PollingDisposalTimeout).ConfigureAwait(false);
            }
        }
        catch (TimeoutException)
        {
            _logger.LogWarning("Polling task did not complete within {Timeout} timeout", _configuration.PollingDisposalTimeout);
        }
        catch (OperationCanceledException)
        {
            // Expected during cancellation
        }

        _cts.Dispose();
        ClearPollingItems();
    }

    // Properties: every polled property mapped to the node, never empty.
    // FailedStatusCode: the bad status the last read returned, or 0 after a good read.
    private record struct PollingItem(
        NodeId NodeId,
        ImmutableArray<RegisteredSubjectProperty> Properties,
        object? LastValue,
        uint FailedStatusCode = 0
    );
}
