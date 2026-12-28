using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor.Connectors;
using Namotion.Interceptor.OpcUa.Client;
using Namotion.Interceptor.OpcUa.Client.Connection;
using Namotion.Interceptor.OpcUa.Tests.Integration.Testing;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Change;
using Opc.Ua;
using Opc.Ua.Client;
using static Namotion.Interceptor.OpcUa.Tests.Client.ClientSourceTestFactory;

namespace Namotion.Interceptor.OpcUa.Tests.Client;

/// <summary>
/// A server that omits the source timestamp of its values, on each path that brings a value into the model. East of UTC
/// the conversion of the missing timestamp threw, west of it the value was stamped with the year 1.
/// </summary>
public class MissingSourceTimestampTests
{
    private static readonly NodeId NameNode = new("Name", 2);

    [Fact]
    public async Task WhenTheInitialStateHasNoSourceTimestamp_ThenTheValueIsAppliedWithTheTimeItWasReceived()
    {
        // Arrange
        await using var client = new Client();
        client.ClaimName();

        // Act
        await client.PropertyWriter.LoadInitialStateAndResumeAsync(CancellationToken.None);

        // Assert
        client.AssertAppliedWithReceivedTime();
    }

    [Fact]
    public async Task WhenANotificationHasNoSourceTimestamp_ThenTheValueIsAppliedWithTheTimeItWasReceived()
    {
        // Arrange
        await using var client = new Client();
        await client.PropertyWriter.LoadInitialStateAndResumeAsync(CancellationToken.None);
        var item = client.CreateItem();
        client.SessionManager.SubscriptionManager.TrackMonitoredItem(item);

        // Act
        client.SessionManager.SubscriptionManager.OnFastDataChange(
            new Subscription(NullTelemetryContext.Instance, new SubscriptionOptions()),
            new DataChangeNotification
            {
                MonitoredItems = [new MonitoredItemNotification { ClientHandle = item.ClientHandle, Value = CreateValue() }]
            },
            []);

        // Assert
        client.AssertAppliedWithReceivedTime();
    }

    [Fact]
    public async Task WhenAPolledValueHasNoSourceTimestamp_ThenTheValueIsAppliedWithTheTimeItWasReceived()
    {
        // Arrange
        await using var client = new Client();
        await client.PropertyWriter.LoadInitialStateAndResumeAsync(CancellationToken.None);
        var pollingManager = client.SessionManager.PollingManager!;

        // Act
        pollingManager.AddItem(client.CreateItem());
        pollingManager.Start();
        await AsyncTestHelpers.WaitUntilAsync(() => client.Source.PollingMetrics.TotalReads >= 2);

        // Assert
        client.AssertAppliedWithReceivedTime();
    }

    private static DataValue CreateValue() => new() { Value = "value", StatusCode = StatusCodes.Good };

    /// <summary>
    /// A source connected to a server that answers every read without a source timestamp.
    /// </summary>
    private sealed class Client : IAsyncDisposable
    {
        private readonly DateTimeOffset _startedAt = DateTimeOffset.UtcNow;

        public Client()
        {
            var configuration = CreateConfiguration();
            configuration.PollingInterval = TimeSpan.FromMilliseconds(100);
            Source = CreateClientSource(configuration: configuration);
            var channel = new FakeServerChannel(configuration.ResolvedTelemetryContext) { Read = _ => CreateValue() };
            PropertyWriter = new SubjectPropertyWriter(Source, NullLogger.Instance);
            SessionManager = new SessionManager(
                Source, PropertyWriter, configuration, Source.PollingMetrics, Source.ReadAfterWriteMetrics, NullLogger.Instance);
            SessionManager.SetSession(channel.CreateSession());
            typeof(OpcUaSubjectClientSource)
                .GetField("_sessionManager", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(Source, SessionManager);
        }

        public OpcUaSubjectClientSource Source { get; }

        public SessionManager SessionManager { get; }

        public SubjectPropertyWriter PropertyWriter { get; }

        private RegisteredSubjectProperty Name =>
            new RegisteredSubject(Source.RootSubject).TryGetProperty(nameof(TestRoot.Name))!;

        public MonitoredItem CreateItem() => new(NullTelemetryContext.Instance)
        {
            StartNodeId = NameNode,
            AttributeId = Opc.Ua.Attributes.Value,
            Handle = Name
        };

        /// <summary>
        /// Makes the name part of the initial state.
        /// </summary>
        public void ClaimName()
        {
            Source.Ownership.ClaimSource(Name.Reference);
            Name.Reference.SetPropertyData(Source.OpcUaNodeIdKey, NameNode);
        }

        public void AssertAppliedWithReceivedTime()
        {
            Assert.Equal("value", ((TestRoot)Source.RootSubject).Name);
            Assert.InRange(Name.Reference.TryGetWriteTimestamp()!.Value, _startedAt, DateTimeOffset.UtcNow);
        }

        // Disposes the session manager as well.
        public ValueTask DisposeAsync() => Source.DisposeAsync();
    }
}
