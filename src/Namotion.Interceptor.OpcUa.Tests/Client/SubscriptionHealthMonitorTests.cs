using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor.OpcUa.Client.Resilience;
using Namotion.Interceptor.Testing;
using Opc.Ua;
using Opc.Ua.Client;
using static Namotion.Interceptor.OpcUa.Tests.Client.ClientSourceTestFactory;

namespace Namotion.Interceptor.OpcUa.Tests.Client;

public class SubscriptionHealthMonitorTests
{
    private static readonly TimeSpan DefaultCheckInterval = CreateConfiguration().SubscriptionHealthCheckInterval;

    [Fact]
    public void WhenItemIsNotCreated_ThenIsUnhealthyReturnsTrue()
    {
        // Arrange
        var item = new MonitoredItem(NullTelemetryContext.Instance);

        // Act
        var isUnhealthy = SubscriptionHealthMonitor.IsUnhealthy(item);

        // Assert
        Assert.True(isUnhealthy);
    }

    [Fact]
    public void WhenItemIsCreatedWithGoodStatus_ThenIsUnhealthyReturnsFalse()
    {
        // Arrange
        var item = CreateMonitoredItem(StatusCodes.Good, created: true);

        // Act
        var isUnhealthy = SubscriptionHealthMonitor.IsUnhealthy(item);

        // Assert
        Assert.False(isUnhealthy);
    }

    [Fact]
    public void WhenItemHasBadStatus_ThenIsUnhealthyReturnsTrue()
    {
        // Arrange
        var item = CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: true);

        // Act
        var isUnhealthy = SubscriptionHealthMonitor.IsUnhealthy(item);

        // Assert
        Assert.True(isUnhealthy);
    }

    [Theory]
    [InlineData(StatusCodes.BadNodeIdInvalid)]
    [InlineData(StatusCodes.BadAttributeIdInvalid)]
    [InlineData(StatusCodes.BadIndexRangeInvalid)]
    [InlineData(StatusCodes.BadTypeMismatch)]
    [InlineData(StatusCodes.BadSecurityModeInsufficient)]
    [InlineData(StatusCodes.BadNotWritable)]
    [InlineData(StatusCodes.BadWriteNotSupported)]
    public void WhenItemHasPermanentBadStatus_ThenIsRetryableReturnsFalse(uint statusCode)
    {
        // Arrange
        var item = CreateMonitoredItem(statusCode, created: true);

        // Act
        var isRetryable = SubscriptionHealthMonitor.IsRetryable(item);

        // Assert
        Assert.False(isRetryable);
    }

    [Theory]
    [InlineData(StatusCodes.BadTooManyMonitoredItems)]
    [InlineData(StatusCodes.BadOutOfService)]
    [InlineData(StatusCodes.BadTimeout)]
    [InlineData(StatusCodes.BadCommunicationError)]
    // Access-scoped codes stay retryable: a server-side permission or AccessLevel change can make
    // the same monitored item succeed without a reconnect, and the health monitor is what notices.
    [InlineData(StatusCodes.BadUserAccessDenied)]
    [InlineData(StatusCodes.BadNotReadable)]
    [InlineData(StatusCodes.BadNotImplemented)]
    // Retried, see OpcUaStatusCodeClassifier.
    [InlineData(StatusCodes.BadNodeIdUnknown)]
    public void WhenItemHasTransientBadStatus_ThenIsRetryableReturnsTrue(uint statusCode)
    {
        // Arrange
        var item = CreateMonitoredItem(statusCode, created: true);

        // Act
        var isRetryable = SubscriptionHealthMonitor.IsRetryable(item);

        // Assert
        Assert.True(isRetryable);
    }

    [Fact]
    public void WhenItemHasGoodStatus_ThenIsRetryableReturnsFalse()
    {
        // Arrange
        var item = CreateMonitoredItem(StatusCodes.Good, created: true);

        // Act
        var isRetryable = SubscriptionHealthMonitor.IsRetryable(item);

        // Assert
        Assert.False(isRetryable);
    }

    [Fact]
    public async Task WhenApplyChangesThrows_ThenSourceReportsFailureOnceAndKeepsItAfterRecovery()
    {
        // Arrange
        await using var source = CreateClientSource();
        var error = new InvalidOperationException("subscription heal failed");
        var reportCount = 0;

        void ReportError(Exception exception)
        {
            Interlocked.Increment(ref reportCount);
            source.ReportBackgroundError(exception);
        }

        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(CreateMonitoredItem(StatusCodes.BadTimeout, created: true));

        var monitor = new SubscriptionHealthMonitor(
            NullLogger.Instance,
            ReportError,
            DefaultCheckInterval,
            applyChangesAsync: (_, _) => Task.FromException(error));

        // Act
        await monitor.CheckAndHealSubscriptionsAsync([subscription], static _ => true, onItemsRecovered: null, CancellationToken.None);

        // Assert
        Assert.Equal(1, Volatile.Read(ref reportCount));
        Assert.Same(error, source.Diagnostics.LastError);

        source.NotifySessionHealthy();
        Assert.Same(error, source.Diagnostics.LastError);
    }

    [Fact]
    public async Task WhenAnItemRecovers_ThenItsSubscriptionIsReported()
    {
        // Arrange - read-after-write registers an item only once it is created, so a healed item needs this.
        var item = CreateMonitoredItem(StatusCodes.BadTimeout, created: false);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(item);
        var monitor = new SubscriptionHealthMonitor(
            NullLogger.Instance,
            static _ => { },
            DefaultCheckInterval,
            applyChangesAsync: (_, _) =>
            {
                item.ServerId = 1;
                item.SetError(ServiceResult.Good);
                return Task.CompletedTask;
            });
        var recovered = new List<Subscription>();

        // Act
        await monitor.CheckAndHealSubscriptionsAsync([subscription], static _ => true, recovered.Add, CancellationToken.None);

        // Assert
        Assert.Same(subscription, Assert.Single(recovered));
    }

    [Fact]
    public async Task WhenNoItemRecovers_ThenNoSubscriptionIsReported()
    {
        // Arrange
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(CreateMonitoredItem(StatusCodes.BadTimeout, created: false));
        var monitor = new SubscriptionHealthMonitor(
            NullLogger.Instance,
            static _ => { },
            DefaultCheckInterval,
            applyChangesAsync: static (_, _) => Task.CompletedTask);
        var recovered = new List<Subscription>();

        // Act
        await monitor.CheckAndHealSubscriptionsAsync([subscription], static _ => true, recovered.Add, CancellationToken.None);

        // Assert
        Assert.Empty(recovered);
    }

    [Fact]
    public async Task WhenAnUnhealthyItemIsNoLongerTracked_ThenItsSubscriptionIsNotHealed()
    {
        // Arrange
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: false));
        var applyCount = 0;
        var monitor = new SubscriptionHealthMonitor(
            NullLogger.Instance,
            static _ => { },
            DefaultCheckInterval,
            applyChangesAsync: (_, _) =>
            {
                applyCount++;
                return Task.CompletedTask;
            });

        // Act
        await monitor.CheckAndHealSubscriptionsAsync([subscription], static _ => false, onItemsRecovered: null, CancellationToken.None);

        // Assert
        Assert.Equal(0, applyCount);
    }

    [Fact]
    public async Task WhenNoItemRecovers_ThenNoWarningIsLogged()
    {
        // Arrange - the item was warned about when it failed, and a node the server does not have never recovers.
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: false));
        var logger = new RecordingLogger();
        var monitor = new SubscriptionHealthMonitor(
            logger,
            static _ => { },
            DefaultCheckInterval,
            applyChangesAsync: static (_, _) => Task.CompletedTask);

        // Act
        await monitor.CheckAndHealSubscriptionsAsync([subscription], static _ => true, onItemsRecovered: null, CancellationToken.None);

        // Assert
        Assert.Empty(logger.Warnings);
    }

    [Fact]
    public void WhenItemIsNotCreatedWithoutAnError_ThenIsRetryableReturnsTrue()
    {
        // Arrange - as after an ApplyChanges that threw for the whole batch.
        var item = CreateMonitoredItem(StatusCodes.Good, created: false);

        // Act
        var isRetryable = SubscriptionHealthMonitor.IsRetryable(item);

        // Assert
        Assert.True(isRetryable);
    }

    [Fact]
    public async Task WhenAnItemWhoseNodeWasUnknownIsCreated_ThenItsSubscriptionIsReported()
    {
        // Arrange
        var item = CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: false);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(item);
        var monitor = new SubscriptionHealthMonitor(
            NullLogger.Instance,
            static _ => { },
            DefaultCheckInterval,
            applyChangesAsync: (_, _) =>
            {
                item.ServerId = 1;
                item.SetError(ServiceResult.Good);
                return Task.CompletedTask;
            });
        var recovered = new List<Subscription>();

        // Act
        await monitor.CheckAndHealSubscriptionsAsync([subscription], static _ => true, recovered.Add, CancellationToken.None);

        // Assert
        Assert.Same(subscription, Assert.Single(recovered));
    }

    [Fact]
    public async Task WhenAllFailedItemsHaveUnknownNodes_ThenTheGapBetweenRetriesDoubles()
    {
        // Arrange
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: false));
        subscription.AddItem(CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: false));
        var checks = new HealthCheckRecorder(DefaultCheckInterval);

        // Act
        await checks.RunAsync(subscription, checkCount: 20, static _ => true);

        // Assert
        Assert.Equal([1, 2, 4, 8, 16], checks.RetriedChecks);
    }

    [Fact]
    public async Task WhenTheGapBetweenRetriesReachesFiveMinutes_ThenItStopsGrowing()
    {
        // Arrange - 60 checks at the default interval of 5 seconds.
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: false));
        var checks = new HealthCheckRecorder(DefaultCheckInterval);

        // Act
        await checks.RunAsync(subscription, checkCount: 200, static _ => true);

        // Assert
        Assert.Equal([1, 2, 4, 8, 16, 32, 64, 124, 184], checks.RetriedChecks);
    }

    [Fact]
    public async Task WhenTheCheckIntervalIsLong_ThenTheGapIsCappedAtFiveMinutesOfChecks()
    {
        // Arrange - four checks of 75 seconds make five minutes.
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: false));
        var checks = new HealthCheckRecorder(TimeSpan.FromSeconds(75));

        // Act
        await checks.RunAsync(subscription, checkCount: 20, static _ => true);

        // Assert
        Assert.Equal([1, 2, 4, 8, 12, 16, 20], checks.RetriedChecks);
    }

    [Fact]
    public async Task WhenAnItemRecoversDuringABackedOffRetry_ThenTheBackoffStartsOver()
    {
        // Arrange
        var recoveringItem = CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: false);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(recoveringItem);
        subscription.AddItem(CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: false));
        var checks = new HealthCheckRecorder(DefaultCheckInterval, onRetry: check =>
        {
            if (check == 8)
            {
                recoveringItem.ServerId = 1;
                recoveringItem.SetError(ServiceResult.Good);
            }
        });

        // Act
        await checks.RunAsync(subscription, checkCount: 12, static _ => true);

        // Assert
        Assert.Equal([1, 2, 4, 8, 9, 10, 12], checks.RetriedChecks);
    }

    [Fact]
    public async Task WhenAFailedItemIsNotAnUnknownNode_ThenItsSubscriptionIsRetriedAtEveryCheck()
    {
        // Arrange
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: false));
        subscription.AddItem(CreateMonitoredItem(StatusCodes.BadTooManyMonitoredItems, created: false));
        var checks = new HealthCheckRecorder(DefaultCheckInterval);

        // Act
        await checks.RunAsync(subscription, checkCount: 8, static _ => true);

        // Assert
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], checks.RetriedChecks);
    }

    [Fact]
    public async Task WhenAnItemWithoutAStatusFails_ThenItsSubscriptionIsRetriedAtEveryCheck()
    {
        // Arrange - as after an ApplyChanges that threw for the whole batch.
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: false));
        subscription.AddItem(CreateMonitoredItem(StatusCodes.Good, created: false));
        var checks = new HealthCheckRecorder(DefaultCheckInterval);

        // Act
        await checks.RunAsync(subscription, checkCount: 4, static _ => true);

        // Assert
        Assert.Equal([1, 2, 3, 4], checks.RetriedChecks);
    }

    [Fact]
    public async Task WhenAnUnknownNodeFailsForAnotherReasonDuringABackedOffRetry_ThenItsSubscriptionIsRetriedAtEveryCheck()
    {
        // Arrange
        var item = CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: false);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(item);
        var checks = new HealthCheckRecorder(DefaultCheckInterval, onRetry: check =>
        {
            if (check == 4)
            {
                item.SetError(new ServiceResult(StatusCodes.BadTooManyMonitoredItems));
            }
        });

        // Act
        await checks.RunAsync(subscription, checkCount: 8, static _ => true);

        // Assert
        Assert.Equal([1, 2, 4, 5, 6, 7, 8], checks.RetriedChecks);
    }

    [Fact]
    public async Task WhenANodeIsUnknownAgainAfterAnotherFailure_ThenTheBackoffStartsOver()
    {
        // Arrange
        var item = CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: false);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(item);
        var checks = new HealthCheckRecorder(DefaultCheckInterval, onRetry: check =>
        {
            if (check == 4)
            {
                item.SetError(new ServiceResult(StatusCodes.BadTooManyMonitoredItems));
            }
            else if (check == 6)
            {
                item.SetError(new ServiceResult(StatusCodes.BadNodeIdUnknown));
            }
        });

        // Act
        await checks.RunAsync(subscription, checkCount: 13, static _ => true);

        // Assert
        Assert.Equal([1, 2, 4, 5, 6, 7, 9, 13], checks.RetriedChecks);
    }

    [Fact]
    public async Task WhenTheOnlyOtherFailedItemIsNoLongerTracked_ThenTheUnknownNodeBacksOff()
    {
        // Arrange
        var unknownNodeItem = CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: false);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(unknownNodeItem);
        subscription.AddItem(CreateMonitoredItem(StatusCodes.BadTooManyMonitoredItems, created: false));
        var checks = new HealthCheckRecorder(DefaultCheckInterval);

        // Act
        await checks.RunAsync(subscription, checkCount: 8, item => item == unknownNodeItem);

        // Assert
        Assert.Equal([1, 2, 4, 8], checks.RetriedChecks);
    }

    [Fact]
    public async Task WhenTheHealOfUnknownNodesThrows_ThenTheGapBetweenRetriesStillDoubles()
    {
        // Arrange
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: false));
        var checks = new HealthCheckRecorder(
            DefaultCheckInterval, onRetry: _ => throw new ServiceResultException(StatusCodes.BadServerHalted));

        // Act
        await checks.RunAsync(subscription, checkCount: 20, static _ => true);

        // Assert
        Assert.Equal([1, 2, 4, 8, 16], checks.RetriedChecks);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAStopCancelsTheHeal_ThenItNeitherLogsAnErrorNorAdvancesTheBackoff(bool isReportedAsServiceResult)
    {
        // Arrange - a failed heal leaves a gap of one check, after which the next check retries.
        using var stop = new CancellationTokenSource();
        var logger = new RecordingLogger();
        var attempts = 0;
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: false));
        var monitor = new SubscriptionHealthMonitor(
            logger,
            static _ => { },
            DefaultCheckInterval,
            applyChangesAsync: (_, _) =>
            {
                switch (++attempts)
                {
                    case 1:
                        throw new ServiceResultException(StatusCodes.BadServerHalted);
                    case 2:
                        stop.Cancel();
                        throw isReportedAsServiceResult
                            ? new ServiceResultException(StatusCodes.BadRequestInterrupted)
                            : new OperationCanceledException(stop.Token);
                    default:
                        return Task.CompletedTask;
                }
            });
        await monitor.CheckAndHealSubscriptionsAsync([subscription], static _ => true, onItemsRecovered: null, CancellationToken.None);

        // Act
        var error = await Record.ExceptionAsync(() =>
            monitor.CheckAndHealSubscriptionsAsync([subscription], static _ => true, onItemsRecovered: null, stop.Token));
        await monitor.CheckAndHealSubscriptionsAsync([subscription], static _ => true, onItemsRecovered: null, CancellationToken.None);

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(error);
        Assert.Equal(3, attempts);
        Assert.Single(logger.Errors);
    }

    [Fact]
    public async Task WhenTheSubjectOfAFailedItemIsDetachedDuringAHeal_ThenNoRecoveryIsReported()
    {
        // Arrange
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: false));
        var tracked = true;
        var logger = new RecordingLogger();
        var monitor = new SubscriptionHealthMonitor(
            logger,
            static _ => { },
            DefaultCheckInterval,
            applyChangesAsync: (_, _) =>
            {
                tracked = false;
                return Task.CompletedTask;
            });
        var recovered = new List<Subscription>();

        // Act
        await monitor.CheckAndHealSubscriptionsAsync([subscription], _ => tracked, recovered.Add, CancellationToken.None);

        // Assert
        Assert.Empty(recovered);
        Assert.DoesNotContain(logger.Entries, entry => entry.Message.Contains("healed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenTheSubjectOfAnotherFailedItemIsDetachedDuringAHeal_ThenTheUnknownNodeKeepsBackingOff()
    {
        // Arrange
        var unknownNodeItem = CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: false);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(unknownNodeItem);
        subscription.AddItem(CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: false));
        var otherItemTracked = true;
        var checks = new HealthCheckRecorder(DefaultCheckInterval, onRetry: _ => otherItemTracked = false);

        // Act
        await checks.RunAsync(subscription, checkCount: 8, item => item == unknownNodeItem || otherItemTracked);

        // Assert
        Assert.Equal([1, 2, 4, 8], checks.RetriedChecks);
    }

    [Fact]
    public async Task WhenTheCheckIntervalIsLongerThanFiveMinutes_ThenUnknownNodesAreRetriedAtEveryCheck()
    {
        // Arrange
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: false));
        var checks = new HealthCheckRecorder(TimeSpan.FromMinutes(10));

        // Act
        await checks.RunAsync(subscription, checkCount: 4, static _ => true);

        // Assert
        Assert.Equal([1, 2, 3, 4], checks.RetriedChecks);
        Assert.Empty(checks.ReportedErrors);
    }

    private static MonitoredItem CreateMonitoredItem(uint statusCode, bool created)
    {
        var item = new MonitoredItem(NullTelemetryContext.Instance)
        {
            StartNodeId = new NodeId("ns=2;s=TestNode"),
            AttributeId = Opc.Ua.Attributes.Value,
            DisplayName = "TestItem"
        };

        if (created)
        {
            // Setting ServerId makes Status.Id != 0, which flips Created to true.
            item.ServerId = 1;
        }

        if (statusCode != StatusCodes.Good)
        {
            item.SetError(new ServiceResult(statusCode));
        }

        return item;
    }

    /// <summary>
    /// Runs numbered health checks, from 1, against one subscription and records the checks that retried it.
    /// </summary>
    private sealed class HealthCheckRecorder
    {
        private readonly SubscriptionHealthMonitor _monitor;
        private int _currentCheck;

        public HealthCheckRecorder(TimeSpan checkInterval, Action<int>? onRetry = null)
        {
            _monitor = new SubscriptionHealthMonitor(
                NullLogger.Instance,
                ReportedErrors.Add,
                checkInterval,
                applyChangesAsync: (_, _) =>
                {
                    RetriedChecks.Add(_currentCheck);
                    onRetry?.Invoke(_currentCheck);
                    return Task.CompletedTask;
                });
        }

        public List<int> RetriedChecks { get; } = [];

        public List<Exception> ReportedErrors { get; } = [];

        public async Task RunAsync(Subscription subscription, int checkCount, Func<MonitoredItem, bool> isTracked)
        {
            for (var check = 1; check <= checkCount; check++)
            {
                _currentCheck = check;
                await _monitor.CheckAndHealSubscriptionsAsync([subscription], isTracked, onItemsRecovered: null, CancellationToken.None);
            }
        }
    }
}
