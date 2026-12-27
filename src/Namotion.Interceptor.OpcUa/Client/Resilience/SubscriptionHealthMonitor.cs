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
    private static readonly TimeSpan MaxUnknownNodeRetryGap = TimeSpan.FromMinutes(5);

    private readonly ILogger _logger;
    private readonly Action<Exception> _reportError;
    private readonly Func<Subscription, CancellationToken, Task> _applyChangesAsync;
    private readonly int _maxUnknownNodeRetryGapChecks;

    // Keyed by object, so a subscription recreated on reconnect starts without a backoff and a dropped one takes its
    // entry with it.
    private readonly ConditionalWeakTable<Subscription, UnknownNodeBackoff> _unknownNodeBackoffs = new();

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
        _maxUnknownNodeRetryGapChecks = Math.Max(1, (int)(MaxUnknownNodeRetryGap / checkInterval));
    }

    /// <summary>
    /// Retries the failed monitored items of every subscription that has any. A subscription whose failed items all
    /// fail with <c>BadNodeIdUnknown</c> backs off: it is retried at the next call, then after 1, 2, 4, 8 and so on
    /// calls, the gap capped as the constructor's check interval states. Any recovered item, or a failed item with
    /// another status, starts the backoff over. Calls must not overlap.
    /// </summary>
    /// <param name="subscriptions">The subscriptions to check.</param>
    /// <param name="isTracked">Whether an item still belongs to a property; an untracked item never triggers a retry.</param>
    /// <param name="onItemsRecovered">Called for a subscription in which at least one item recovered.</param>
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
                var (unhealthyCount, onlyUnknownNodes) = GetUnhealthyItems(subscription, isTracked);
                if (unhealthyCount == 0)
                {
                    _unknownNodeBackoffs.Remove(subscription);
                    continue;
                }

                UnknownNodeBackoff? backoff = null;
                if (!onlyUnknownNodes)
                {
                    _unknownNodeBackoffs.Remove(subscription);
                }
                else if (_unknownNodeBackoffs.TryGetValue(subscription, out backoff) && backoff.ChecksToSkip > 0)
                {
                    backoff.ChecksToSkip--;
                    continue;
                }

                try
                {
                    // Try to heal failed monitored items by reapplying the subscription changes
                    await _applyChangesAsync(subscription, cancellationToken).ConfigureAwait(false);

                    var (stillUnhealthyCount, stillOnlyUnknownNodes) = GetUnhealthyItems(subscription, isTracked);
                    if (stillUnhealthyCount < unhealthyCount)
                    {
                        onItemsRecovered?.Invoke(subscription);
                    }

                    if (stillUnhealthyCount > 0 && stillUnhealthyCount >= unhealthyCount && stillOnlyUnknownNodes)
                    {
                        backoff ??= _unknownNodeBackoffs.GetValue(subscription, static _ => new UnknownNodeBackoff());
                        backoff.Gap = Math.Clamp(backoff.Gap * 2, 1, _maxUnknownNodeRetryGapChecks);
                        backoff.ChecksToSkip = backoff.Gap - 1;
                    }
                    else
                    {
                        _unknownNodeBackoffs.Remove(subscription);
                    }

                    if (stillUnhealthyCount == 0)
                    {
                        _logger.LogInformation(
                            "OPC UA subscription {Id} healed successfully: All {Count} items now healthy.",
                            subscription.Id, unhealthyCount);
                    }
                    else if (stillUnhealthyCount < unhealthyCount)
                    {
                        _logger.LogWarning(
                            "OPC UA subscription {Id} healed partially: {Healthy}/{Total} items recovered.",
                            subscription.Id, unhealthyCount - stillUnhealthyCount, unhealthyCount);
                    }
                    else
                    {
                        // Each item was warned about when it failed, and a node the server does not have yet keeps failing.
                        _logger.LogDebug(
                            "OPC UA subscription {Id}: none of {Total} failed items recovered.", subscription.Id, unhealthyCount);
                    }
                }
                catch (Exception ex)
                {
                    ReportErrorIfRunning(ex, cancellationToken);
                    _logger.LogError(ex, "Failed to heal OPC UA subscription {Id}.", subscription.Id);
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

    private void ReportErrorIfRunning(Exception error, CancellationToken cancellationToken)
    {
        if (!cancellationToken.IsCancellationRequested)
        {
            _reportError(error);
        }
    }

    private static (int Count, bool OnlyUnknownNodes) GetUnhealthyItems(Subscription subscription, Func<MonitoredItem, bool> isTracked)
    {
        var count = 0;
        var onlyUnknownNodes = true;
        foreach (var item in subscription.MonitoredItems)
        {
            if (IsUnhealthy(item) && IsRetryable(item) && isTracked(item))
            {
                count++;
                onlyUnknownNodes &= IsNodeUnknown(item);
            }
        }
        return (count, onlyUnknownNodes);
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
    /// The retry backoff of a subscription whose failed items all wait for unknown nodes, counted in health checks.
    /// </summary>
    private sealed class UnknownNodeBackoff
    {
        // The checks from the last retry to the next one, 0 before the first retry.
        public int Gap;

        public int ChecksToSkip;
    }
}
