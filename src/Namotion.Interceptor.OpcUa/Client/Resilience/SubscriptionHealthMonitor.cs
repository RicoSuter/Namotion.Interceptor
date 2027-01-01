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

    // Weak, because a reconnect replaces the subscriptions.
    private readonly ConditionalWeakTable<Subscription, RetryBackoff> _backoffs = new();

    public SubscriptionHealthMonitor(
        ILogger logger,
        Action<Exception> reportError,
        Func<Subscription, CancellationToken, Task>? applyChangesAsync = null)
    {
        _logger = logger;
        _reportError = reportError;
        _applyChangesAsync = applyChangesAsync ??
            (static (subscription, cancellationToken) => subscription.ApplyChangesAsync(cancellationToken));
    }

    /// <summary>
    /// Retries the failed monitored items of every subscription that has any. A subscription in which only unknown nodes
    /// fail is retried less and less often until their number changes. Calls must not overlap.
    /// </summary>
    /// <param name="subscriptions">The subscriptions to check.</param>
    /// <param name="onItemsRecovered">Called for a subscription in which at least one item recovered.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async Task CheckAndHealSubscriptionsAsync(
        IReadOnlyCollection<Subscription> subscriptions,
        Action<Subscription>? onItemsRecovered,
        CancellationToken cancellationToken)
    {
        try
        {
            foreach (var subscription in subscriptions)
            {
                var unhealthyCount = GetUnhealthyCount(subscription);
                if (unhealthyCount == 0)
                {
                    _backoffs.Remove(subscription);
                    continue;
                }

                // Other failures end within a few checks, by recovering or by the escalation to polling.
                var onlyUnknownNodes = HasOnlyUnknownNodes(subscription);
                var backoff = _backoffs.GetOrCreateValue(subscription);
                if (onlyUnknownNodes && backoff.ShouldSkip(unhealthyCount))
                {
                    continue;
                }

                try
                {
                    await DeleteCreatedItemsOfUnknownNodesAsync(subscription, cancellationToken).ConfigureAwait(false);

                    // Try to heal failed monitored items by reapplying the subscription changes
                    await _applyChangesAsync(subscription, cancellationToken).ConfigureAwait(false);

                    var stillUnhealthyCount = GetUnhealthyCount(subscription);
                    if (stillUnhealthyCount < unhealthyCount)
                    {
                        onItemsRecovered?.Invoke(subscription);
                    }

                    if (stillUnhealthyCount == 0)
                    {
                        _logger.LogInformation(
                            "OPC UA subscription {Id} healed successfully: All {Count} items now healthy.",
                            subscription.Id, unhealthyCount);
                    }
                    else
                    {
                        _logger.LogWarning(
                            "OPC UA subscription {Id} healed partially: {Healthy}/{Total} items recovered.",
                            subscription.Id, unhealthyCount - stillUnhealthyCount, unhealthyCount);
                    }
                }
                catch (Exception ex)
                {
                    ReportErrorIfRunning(ex, cancellationToken);
                    _logger.LogError(ex, "Failed to heal OPC UA subscription {Id}.", subscription.Id);
                }

                backoff.RecordRetry(startOver: !onlyUnknownNodes);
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

    /// <summary>
    /// Deletes the items the server created but whose node it reported as unknown since, because applying the changes
    /// only creates items that do not exist.
    /// </summary>
    private static async Task DeleteCreatedItemsOfUnknownNodesAsync(Subscription subscription, CancellationToken cancellationToken)
    {
        var items = subscription.MonitoredItems.Where(static item => item.Created && IsNodeUnknown(item)).ToArray();
        if (items.Length == 0 || subscription.Session is not { } session)
        {
            return;
        }

        // Not RemoveItem and AddItem: a reconnect that copies the subscription between the two would lose the item.
        // The results do not matter, because the server refuses only items it no longer has.
        await session.DeleteMonitoredItemsAsync(
            null, subscription.Id, [.. items.Select(static item => item.Status.Id)], cancellationToken).ConfigureAwait(false);

        foreach (var item in items)
        {
            item.ServerId = 0;
        }
    }

    private void ReportErrorIfRunning(Exception error, CancellationToken cancellationToken)
    {
        if (!cancellationToken.IsCancellationRequested)
        {
            _reportError(error);
        }
    }

    private static int GetUnhealthyCount(Subscription subscription)
    {
        var count = 0;
        foreach (var item in subscription.MonitoredItems)
        {
            if (IsUnhealthy(item) && IsRetryable(item))
            {
                count++;
            }
        }
        return count;
    }

    private static bool HasOnlyUnknownNodes(Subscription subscription)
    {
        foreach (var item in subscription.MonitoredItems)
        {
            if (IsUnhealthy(item) && IsRetryable(item) && !IsNodeUnknown(item))
            {
                return false;
            }
        }
        return true;
    }

    internal static bool IsNodeUnknown(MonitoredItem item) =>
        item.Status?.Error?.StatusCode == StatusCodes.BadNodeIdUnknown;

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
    /// Returns false for permanent design-time errors, true for transient errors.
    /// </summary>
    internal static bool IsRetryable(MonitoredItem item)
    {
        var statusCode = item.Status?.Error?.StatusCode ?? StatusCodes.Good;
        return OpcUaStatusCodeClassifier.IsRecoverableWithinSession(statusCode);
    }

    /// <summary>
    /// Counts health checks between the retries of one subscription. Not thread-safe.
    /// </summary>
    private sealed class RetryBackoff
    {
        // Five minutes at the default interval, which bounds how long a node that appears stays unnoticed.
        private const int MaxChecksBetweenRetries = 60;

        private int _checksBetweenRetries;
        private int _checksToSkip;
        private int _unhealthyCount;

        public bool ShouldSkip(int unhealthyCount)
        {
            // Compared between checks and not right after a retry, because a server can create an item and only then
            // report its node as unknown. Such an item must back off as well.
            if (_unhealthyCount != unhealthyCount)
            {
                _unhealthyCount = unhealthyCount;
                _checksBetweenRetries = 0;
                _checksToSkip = 0;
            }

            if (_checksToSkip == 0)
            {
                return false;
            }

            _checksToSkip--;
            return true;
        }

        public void RecordRetry(bool startOver)
        {
            _checksBetweenRetries = startOver ? 1 : Math.Clamp(_checksBetweenRetries * 2, 1, MaxChecksBetweenRetries);
            _checksToSkip = _checksBetweenRetries - 1;
        }
    }
}
