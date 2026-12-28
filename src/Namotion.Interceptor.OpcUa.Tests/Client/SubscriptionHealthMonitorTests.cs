using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Namotion.Interceptor.OpcUa.Client.Resilience;
using Opc.Ua;
using Opc.Ua.Client;
using static Namotion.Interceptor.OpcUa.Tests.Client.ClientSourceTestFactory;

namespace Namotion.Interceptor.OpcUa.Tests.Client;

public class SubscriptionHealthMonitorTests
{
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
    [InlineData(StatusCodes.BadNodeIdUnknown)]
    [InlineData(StatusCodes.BadTooManyMonitoredItems)]
    [InlineData(StatusCodes.BadOutOfService)]
    [InlineData(StatusCodes.BadTimeout)]
    [InlineData(StatusCodes.BadCommunicationError)]
    // Access-scoped codes stay retryable: a server-side permission or AccessLevel change can make
    // the same monitored item succeed without a reconnect, and the health monitor is what notices.
    [InlineData(StatusCodes.BadUserAccessDenied)]
    [InlineData(StatusCodes.BadNotReadable)]
    [InlineData(StatusCodes.BadNotImplemented)]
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
            applyChangesAsync: (_, _) => Task.FromException(error));

        // Act
        await monitor.CheckAndHealSubscriptionsAsync([subscription], onItemsRecovered: null, CancellationToken.None);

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
            applyChangesAsync: (_, _) =>
            {
                item.ServerId = 1;
                item.SetError(ServiceResult.Good);
                return Task.CompletedTask;
            });
        var recovered = new List<Subscription>();

        // Act
        await monitor.CheckAndHealSubscriptionsAsync([subscription], recovered.Add, CancellationToken.None);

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
            applyChangesAsync: static (_, _) => Task.CompletedTask);
        var recovered = new List<Subscription>();

        // Act
        await monitor.CheckAndHealSubscriptionsAsync([subscription], recovered.Add, CancellationToken.None);

        // Assert
        Assert.Empty(recovered);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenOnlyUnknownNodesFail_ThenTheGapBetweenRetriesDoublesUpToSixtyChecks(bool throws)
    {
        // Arrange
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: false));
        var check = 0;
        var retriedChecks = new List<int>();
        var monitor = new SubscriptionHealthMonitor(NullLogger.Instance, static _ => { }, (_, _) =>
        {
            retriedChecks.Add(check);
            return throws ? Task.FromException(new InvalidOperationException()) : Task.CompletedTask;
        });

        // Act
        for (check = 1; check <= 184; check++)
        {
            await monitor.CheckAndHealSubscriptionsAsync([subscription], onItemsRecovered: null, CancellationToken.None);
        }

        // Assert
        Assert.Equal([1, 2, 4, 8, 16, 32, 64, 124, 184], retriedChecks);
    }

    [Fact]
    public async Task WhenAnUnknownNodeAppears_ThenTheBackoffForTheRemainingOnesStartsOver()
    {
        // Arrange - two unknown nodes, of which one appears at the retry at check 8.
        var item = CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: false);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(item);
        subscription.AddItem(CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: false));
        var check = 0;
        var retriedChecks = new List<int>();
        var monitor = new SubscriptionHealthMonitor(NullLogger.Instance, static _ => { }, (_, _) =>
        {
            retriedChecks.Add(check);
            if (check == 8)
            {
                item.ServerId = 1;
                item.SetError(ServiceResult.Good);
            }

            return Task.CompletedTask;
        });

        // Act
        for (check = 1; check <= 14; check++)
        {
            await monitor.CheckAndHealSubscriptionsAsync([subscription], onItemsRecovered: null, CancellationToken.None);
        }

        // Assert
        Assert.Equal([1, 2, 4, 8, 9, 10, 12], retriedChecks);
    }

    [Fact]
    public async Task WhenTheServerCreatesAnItemAndReportsItsNodeAsUnknownAfterwards_ThenTheRetriesBackOff()
    {
        // Arrange
        var item = CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: false);
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(item);
        var check = 0;
        var retriedChecks = new List<int>();
        var monitor = new SubscriptionHealthMonitor(NullLogger.Instance, static _ => { }, (_, _) =>
        {
            retriedChecks.Add(check);
            item.ServerId = 1;
            item.SetError(ServiceResult.Good);
            return Task.CompletedTask;
        });

        // Act
        for (check = 1; check <= 16; check++)
        {
            await monitor.CheckAndHealSubscriptionsAsync([subscription], onItemsRecovered: null, CancellationToken.None);
            item.SetError(new ServiceResult(StatusCodes.BadNodeIdUnknown));
        }

        // Assert
        Assert.Equal([1, 2, 4, 8, 16], retriedChecks);
    }

    [Fact]
    public async Task WhenAnotherNodeBecomesUnknown_ThenTheBackoffStartsOver()
    {
        // Arrange - the second node becomes unknown after check 8.
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: false));
        var check = 0;
        var retriedChecks = new List<int>();
        var monitor = new SubscriptionHealthMonitor(NullLogger.Instance, static _ => { }, (_, _) =>
        {
            retriedChecks.Add(check);
            return Task.CompletedTask;
        });

        // Act
        for (check = 1; check <= 10; check++)
        {
            if (check == 9)
            {
                subscription.AddItem(CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: false));
            }

            await monitor.CheckAndHealSubscriptionsAsync([subscription], onItemsRecovered: null, CancellationToken.None);
        }

        // Assert
        Assert.Equal([1, 2, 4, 8, 9, 10], retriedChecks);
    }

    [Fact]
    public async Task WhenAnotherItemFailsNextToAnUnknownNode_ThenTheSubscriptionIsRetriedAtEveryCheck()
    {
        // Arrange
        var subscription = new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions());
        subscription.AddItem(CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: false));
        subscription.AddItem(CreateMonitoredItem(StatusCodes.BadOutOfService, created: false));
        var retryCount = 0;
        var monitor = new SubscriptionHealthMonitor(NullLogger.Instance, static _ => { }, (_, _) =>
        {
            retryCount++;
            return Task.CompletedTask;
        });

        // Act
        for (var check = 0; check < 20; check++)
        {
            await monitor.CheckAndHealSubscriptionsAsync([subscription], onItemsRecovered: null, CancellationToken.None);
        }

        // Assert
        Assert.Equal(20, retryCount);
    }

    [Fact]
    public async Task WhenTheNodeOfACreatedItemIsUnknown_ThenOnlyThatItemIsDeletedAndCreatedAgain()
    {
        // Arrange
        var unknownItem = CreateMonitoredItem(StatusCodes.BadNodeIdUnknown, created: true);
        unknownItem.ServerId = 7;
        var healthyItem = CreateMonitoredItem(StatusCodes.Good, created: true);
        var deletedIds = new List<uint>();
        var session = new Mock<ISession>();
        session
            .Setup(value => value.DeleteMonitoredItemsAsync(
                It.IsAny<RequestHeader>(), It.IsAny<uint>(), It.IsAny<UInt32Collection>(), It.IsAny<CancellationToken>()))
            .Callback((RequestHeader _, uint _, UInt32Collection ids, CancellationToken _) => deletedIds.AddRange(ids))
            .ReturnsAsync(new DeleteMonitoredItemsResponse());
        var subscription = new SubscriptionWithSession(session.Object);
        subscription.AddItem(unknownItem);
        subscription.AddItem(healthyItem);
        var itemsToCreate = new List<MonitoredItem>();
        var monitor = new SubscriptionHealthMonitor(NullLogger.Instance, static _ => { }, (_, _) =>
        {
            itemsToCreate.AddRange(subscription.MonitoredItems.Where(item => !item.Created));
            return Task.CompletedTask;
        });

        // Act
        await monitor.CheckAndHealSubscriptionsAsync([subscription], onItemsRecovered: null, CancellationToken.None);

        // Assert
        Assert.Equal([7u], deletedIds);
        Assert.Same(unknownItem, Assert.Single(itemsToCreate));
    }

    private sealed class SubscriptionWithSession : Subscription
    {
        public SubscriptionWithSession(ISession session)
            : base(NullTelemetryContext.Instance, new SubscriptionOptions()) => Session = session;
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
}
