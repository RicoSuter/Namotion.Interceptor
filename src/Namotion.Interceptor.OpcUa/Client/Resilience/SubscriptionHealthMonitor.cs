using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Opc.Ua;
using Opc.Ua.Client;

namespace Namotion.Interceptor.OpcUa.Client.Resilience;

/// <summary>
/// Monitors OPC UA subscription health and automatically retries failed monitored items.
/// Periodically checks for unhealthy items and attempts to heal them by calling ApplyChanges.
/// </summary>
internal sealed class SubscriptionHealthMonitor
{
    private readonly ILogger _logger;
    private readonly Action<Exception> _reportError;
    private readonly Func<Subscription, CancellationToken, Task> _applyChangesAsync;
    private readonly ConditionalWeakTable<Subscription, HealthCheckBackoff>.CreateValueCallback _createUnknownNodeBackoff;

    // Keyed by object, so a subscription recreated on reconnect starts without a backoff and a dropped one takes its
    // entry with it.
    private readonly ConditionalWeakTable<Subscription, HealthCheckBackoff> _unknownNodeBackoffs = new();

    // The failed items of the subscription being healed, reused because calls do not overlap. Cleared after each
    // subscription so it does not keep a dropped subscription's items alive.
    private readonly List<MonitoredItem> _failedItems = [];

    /// <param name="logger">The logger.</param>
    /// <param name="reportError">Reports a failure of a heal round.</param>
    /// <param name="checkInterval">
    /// The time between two calls of <see cref="CheckAndHealSubscriptionsAsync"/>. The backoff for unknown nodes is
    /// capped at the most calls that fit into five minutes, and at least one.
    /// </param>
    /// <param name="applyChangesAsync">Applies the changes of a subscription; defaults to the SDK's ApplyChanges.</param>
    public SubscriptionHealthMonitor(
        ILogger logger,
        Action<Exception> reportError,
        TimeSpan checkInterval,
        Func<Subscription, CancellationToken, Task>? applyChangesAsync = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(checkInterval, TimeSpan.Zero);

        _logger = logger;
        _reportError = reportError;
        _applyChangesAsync = applyChangesAsync ??
            (static (subscription, cancellationToken) => subscription.ApplyChangesAsync(cancellationToken));
        var maxGapChecks = HealthCheckBackoff.GetMaxGapChecks(checkInterval);
        _createUnknownNodeBackoff = _ => new HealthCheckBackoff(maxGapChecks);
    }

    /// <summary>
    /// Retries the failed monitored items of every subscription that has any. A subscription whose failed items all
    /// fail with <c>BadNodeIdUnknown</c> backs off: it is retried at the next call, then after 1, 2, 4, 8 and so on
    /// calls, the gap capped as the constructor's check interval states, also when the retry throws. Any recovered
    /// item, or a failed item with another status, starts the backoff over. Calls must not overlap.
    /// </summary>
    /// <param name="subscriptions">The subscriptions to check.</param>
    /// <param name="isTracked">Whether an item still belongs to a property; an untracked item never triggers a retry.</param>
    /// <param name="onItemsRecovered">
    /// Called for a subscription in which at least one item that failed before the retry is healthy after it.
    /// </param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async Task CheckAndHealSubscriptionsAsync(
        IReadOnlyCollection<Subscription> subscriptions,
        Func<MonitoredItem, bool> isTracked,
        Action<Subscription>? onItemsRecovered,
        CancellationToken cancellationToken)
    {
        try
        {
            foreach (var subscription in subscriptions)
            {
                try
                {
                    await CheckAndHealSubscriptionAsync(subscription, isTracked, onItemsRecovered, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    ReportErrorIfRunning(ex, cancellationToken);
                    _logger.LogError(ex, "Failed to heal OPC UA subscription {Id}.", subscription.Id);
                }
                finally
                {
                    _failedItems.Clear();
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            ReportErrorIfRunning(ex, cancellationToken);
            _logger.LogError(ex, "OPC UA subscription health check failed.");
        }
    }

    private async Task CheckAndHealSubscriptionAsync(
        Subscription subscription,
        Func<MonitoredItem, bool> isTracked,
        Action<Subscription>? onItemsRecovered,
        CancellationToken cancellationToken)
    {
        var onlyUnknownNodes = CollectFailedItems(subscription, isTracked, _failedItems);
        var failedCount = _failedItems.Count;
        if (failedCount == 0)
        {
            _unknownNodeBackoffs.Remove(subscription);
            return;
        }

        HealthCheckBackoff? backoff = null;
        if (!onlyUnknownNodes)
        {
            _unknownNodeBackoffs.Remove(subscription);
        }
        else if (_unknownNodeBackoffs.TryGetValue(subscription, out backoff) && backoff.ShouldSkip())
        {
            return;
        }

        try
        {
            // Try to heal failed monitored items by reapplying the subscription changes
            await _applyChangesAsync(subscription, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (cancellationToken.IsCancellationRequested && ex is not OperationCanceledException)
        {
            // The SDK can report a cancellation as another exception. A stop is neither a failed heal nor a reason to
            // back off.
            throw new OperationCanceledException(ex.Message, ex, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ReportErrorIfRunning(ex, cancellationToken);
            _logger.LogError(ex, "Failed to heal OPC UA subscription {Id}.", subscription.Id);

            if (onlyUnknownNodes)
            {
                (backoff ?? _unknownNodeBackoffs.GetValue(subscription, _createUnknownNodeBackoff)).RecordFailure();
            }

            return;
        }

        // Counted over the items that failed before the retry rather than by comparing counts, so an item whose subject
        // was detached meanwhile does not pass for a recovered one.
        var recoveredCount = 0;
        foreach (var item in _failedItems)
        {
            if (!IsUnhealthy(item))
            {
                recoveredCount++;
            }
        }

        if (recoveredCount > 0)
        {
            onItemsRecovered?.Invoke(subscription);
        }

        if (recoveredCount == 0 && CollectFailedItems(subscription, isTracked, failedItems: null))
        {
            (backoff ?? _unknownNodeBackoffs.GetValue(subscription, _createUnknownNodeBackoff)).RecordFailure();
        }
        else
        {
            _unknownNodeBackoffs.Remove(subscription);
        }

        if (recoveredCount == failedCount)
        {
            _logger.LogInformation(
                "OPC UA subscription {Id} healed successfully: All {Count} items now healthy.",
                subscription.Id, failedCount);
        }
        else if (recoveredCount > 0)
        {
            _logger.LogWarning(
                "OPC UA subscription {Id} healed partially: {Healthy}/{Total} items recovered.",
                subscription.Id, recoveredCount, failedCount);
        }
        else
        {
            // Each item was warned about when it failed, and a node the server does not have yet keeps failing.
            _logger.LogDebug(
                "OPC UA subscription {Id}: none of {Total} failed items recovered.", subscription.Id, failedCount);
        }
    }

    private void ReportErrorIfRunning(Exception error, CancellationToken cancellationToken)
    {
        if (!cancellationToken.IsCancellationRequested)
        {
            _reportError(error);
        }
    }

    /// <summary>
    /// Collects the tracked, retryable failed items of a subscription into <paramref name="failedItems"/>, if given.
    /// Returns whether there is at least one and all of them wait for unknown nodes.
    /// </summary>
    private static bool CollectFailedItems(Subscription subscription, Func<MonitoredItem, bool> isTracked, List<MonitoredItem>? failedItems)
    {
        var any = false;
        var onlyUnknownNodes = true;
        foreach (var item in subscription.MonitoredItems)
        {
            if (IsUnhealthy(item) && IsRetryable(item) && isTracked(item))
            {
                any = true;
                onlyUnknownNodes &= IsNodeUnknown(item);
                failedItems?.Add(item);
            }
        }
        return any && onlyUnknownNodes;
    }

    /// <summary>
    /// Determines if a monitored item is unhealthy (not created or has bad status).
    /// </summary>
    internal static bool IsUnhealthy(MonitoredItem item)
    {
        var statusCode = item.Status?.Error?.StatusCode ?? StatusCodes.Good;
        return !item.Created || StatusCode.IsBad(statusCode);
    }

    /// <summary>
    /// Determines if a failed monitored item should be retried.
    /// Returns false for permanent design-time errors, true for transient errors and for an item that is not created and
    /// has no status of its own, as after an ApplyChanges that failed for the whole batch.
    /// </summary>
    internal static bool IsRetryable(MonitoredItem item)
    {
        var statusCode = item.Status?.Error?.StatusCode ?? StatusCodes.Good;
        return StatusCode.IsGood(statusCode)
            ? !item.Created
            : OpcUaStatusCodeClassifier.IsTransientError(statusCode);
    }

    /// <summary>
    /// Determines if a monitored item failed because the server does not know its node. Such an item is retried, but
    /// never escalated to polling, because a read cannot reach the node either.
    /// </summary>
    internal static bool IsNodeUnknown(MonitoredItem item) =>
        item.Status?.Error?.StatusCode == StatusCodes.BadNodeIdUnknown;

    /// <summary>
    /// Determines if a failed monitored item has no status of its own, as after an ApplyChanges that failed for the
    /// whole batch. Only meaningful for an item <see cref="IsUnhealthy"/> accepts.
    /// </summary>
    internal static bool HasNoStatus(MonitoredItem item) =>
        StatusCode.IsGood(item.Status?.Error?.StatusCode ?? StatusCodes.Good);
}
