using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reactive.Concurrency;
using Namotion.Devices.ZWave.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.ZWave;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Diagnostics;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing.Simulation;
using static Namotion.Devices.ZWave.Tests.Testing.ZWaveHubWaits;

namespace Namotion.Devices.ZWave.Tests;

public class ZWaveLinkDiagnosticsTests
{
    [Fact]
    public async Task WhenTheHubReadsLinkDiagnostics_ThenADeviceHasLinkWithTheCountsOfItsNode()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator);

        // Act
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);

        // Assert
        var link = hub.Devices[20].Link;
        Assert.NotNull(link);
        var node = hub.Controller!.Nodes[20];
        await AsyncTestHelpers.WaitUntilAsync(
            () => link.TransmitCount == node.LinkStatistics!.Value.TransmitCount && link.ReceivedCount == node.LinkStatistics.Value.ReceivedCount,
            () => $"{link.TransmitCount} {link.ReceivedCount}");
        Assert.True(link.TransmitCount > 0);
        Assert.Equal(0, link.TransmitFailureCount);
        Assert.Equal(0, link.CommandFailureCount);
        Assert.Equal(0, link.ResponseTimeoutCount);
        Assert.Equal(0, link.ReceiveErrorCount);
        Assert.Equal(ZWaveTransmitStatus.Ok, link.LastTransmitStatus);
        Assert.Equal("Link", link.Title);
    }

    [Fact]
    public async Task WhenACommandIsRetried_ThenTwoTransmitFailuresAreCounted()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var component = await WaitForSwitchAsync(hub, 20, 0);
        var link = hub.Devices[20].Link!;
        simulator.Nodes[20].MissedAcknowledgements = 2;

        // Act
        await component.TurnOnAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => link.TransmitFailureCount == 2, () => $"{link.TransmitFailureCount}");
        Assert.Equal(0, link.CommandFailureCount);
    }

    [Fact]
    public async Task WhenTheHubReconnectsAndAnotherAttemptFails_ThenTheTotalsKeepCountingAndNeverDecrease()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var host = ZWaveTestHost.Create(simulator);
        var hub = host.Hub!;
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var component = await WaitForSwitchAsync(hub, 20, 0);
        var device = hub.Devices[20];
        var link = device.Link!;
        simulator.Nodes[20].MissedAcknowledgements = 2;
        await component.TurnOnAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => link.TransmitFailureCount == 2, () => $"{link.TransmitFailureCount}");
        var transmitCountBeforeReconnect = link.TransmitCount!.Value;
        var counts = new ConcurrentQueue<(string Name, long? Value)>();
        using var observer = ((IInterceptorSubject)host).Context.GetPropertyChangeObservable(ImmediateScheduler.Instance).Subscribe(change =>
        {
            if (ReferenceEquals(change.Property.Subject, link) && change.Property.Name is nameof(ZWaveLinkDiagnostics.TransmitCount) or nameof(ZWaveLinkDiagnostics.TransmitFailureCount))
            {
                counts.Enqueue((change.Property.Name, change.GetNewValue<long?>()));
            }
        });

        // Act
        await hub.ReconnectAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountConnects() == 2 && hub.IsConnected && device.InterviewOutcome == ZWaveInterviewOutcome.Complete);
        simulator.Nodes[20].MissedAcknowledgements = 1;
        await component.TurnOnAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => link.TransmitFailureCount == 3, () => $"{link.TransmitFailureCount}");
        Assert.Same(link, device.Link);
        Assert.True(link.TransmitCount > transmitCountBeforeReconnect);
        AssertNeverDecreases(counts, nameof(ZWaveLinkDiagnostics.TransmitCount), transmitCountBeforeReconnect);
        AssertNeverDecreases(counts, nameof(ZWaveLinkDiagnostics.TransmitFailureCount), 2);
    }

    [Fact]
    public async Task WhenCountsOfThePreviousConnectionWereNotHandled_ThenTheTotalsStillContainThem()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var device = TestDevices.CreateDevice(20);
        var first = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);
        device.Bind(first.Nodes[20]);
        // No handler applies the counts of these transmissions before the disconnect.
        await first.Nodes[20].Endpoints[0].SendAsync(new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.On }).WaitAsync(TestTimeouts.Default);
        await first.Nodes[20].Endpoints[0].SendAsync(new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.Off }).WaitAsync(TestTimeouts.Default);
        await first.DisposeAsync();
        var firstFinal = first.Nodes[20].LinkStatistics!.Value;
        await using var second = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);

        // Act
        device.Bind(second.Nodes[20]);

        // Assert
        Assert.True(firstFinal.TransmitCount >= 2);
        Assert.Equal(firstFinal.TransmitCount + second.Nodes[20].LinkStatistics!.Value.TransmitCount, device.Link!.TransmitCount);
    }

    [Fact]
    public async Task WhenTheStickDoesNotAnswerTheRouteReadAfterAReconnect_ThenTheRouteKeepsItsPreviousText()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(3), SimulatedNodes.BinarySwitch(20));
        simulator.PriorityRoutes[20] = [20, 0x01, 3, 0x00, 0x00, 0x00, 0x03];
        simulator.Neighbors[20] = [3];
        var host = ZWaveTestHost.Create(simulator);
        var hub = host.Hub!;
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);
        var device = hub.Devices[20];
        var link = device.Link!;
        await AsyncTestHelpers.WaitUntilAsync(() => link.Route is not null && link.Neighbors is not null, () => link.Route);
        var route = link.Route;
        var neighbors = link.Neighbors;
        var routes = new ConcurrentQueue<string?>();
        using var observer = ((IInterceptorSubject)host).Context.GetPropertyChangeObservable(ImmediateScheduler.Instance).Subscribe(change =>
        {
            if (ReferenceEquals(change.Property.Subject, link) && change.Property.Name == nameof(ZWaveLinkDiagnostics.Route))
            {
                routes.Enqueue(change.GetNewValue<string?>());
            }
        });
        simulator.PriorityRouteAnswer = SimulatedAnswer.Silent;
        var routeReadsBefore = CountRouteReads(simulator);

        var readTimeBefore = link.LastReadTime;

        // Act
        await hub.ReconnectAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() =>
            simulator.CountConnects() == 2 && hub.IsConnected && CountRouteReads(simulator) > routeReadsBefore &&
            simulator.Time.CountActiveTimers(SerialApiDriver.DiagnosticResponseTimeout) > 0);
        var routeWhileUnanswered = link.Route;
        // The route read times out, so the new connection reads only the neighbors, which sets the read time.
        simulator.Time.Advance(SerialApiDriver.DiagnosticResponseTimeout);
        await AsyncTestHelpers.WaitUntilAsync(() => link.LastReadTime > readTimeBefore, () => $"{link.LastReadTime}");

        // Assert
        Assert.Same(link, device.Link);
        Assert.Equal(route, routeWhileUnanswered);
        Assert.Equal(route, link.Route);
        Assert.Equal(neighbors, link.Neighbors);
        Assert.Equal([3], Assert.IsType<int[]>(link.RepeaterNodeIds));
        Assert.Empty(routes);
    }

    [Fact]
    public void WhenANewConnectionDoesNotKnowTheRouteYet_ThenThePreviousValuesAreKeptUntilItKnowsThem()
    {
        // Arrange
        var link = CreateLink();
        var firstReadTime = new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);
        var secondReadTime = firstReadTime.AddHours(1);
        link.Bind(CreateStatistics(
            signalStrength: new ZWaveRssi(-70),
            route: new ZWaveRoute(ZWaveRouteKind.LastWorking, [3], ZWaveRouteSpeed.Speed40K) { FailedHop = (3, 7) },
            neighbors: [3],
            lastReadTime: firstReadTime));

        // Act
        link.Bind(CreateStatistics());
        var whileUnknown = (link.RepeaterNodeIds, link.NeighborNodeIds, link.RouteSpeed, link.FailedHop, link.SignalStrength, link.LastReadTime);
        link.Apply(CreateStatistics(
            signalStrength: new ZWaveRssi(-60),
            route: new ZWaveRoute(ZWaveRouteKind.LastWorking, [], ZWaveRouteSpeed.Speed100K),
            neighbors: [1],
            lastReadTime: secondReadTime));

        // Assert
        Assert.Equal([3], Assert.IsType<int[]>(whileUnknown.RepeaterNodeIds));
        Assert.Equal([3], Assert.IsType<int[]>(whileUnknown.NeighborNodeIds));
        Assert.Equal("40 kbit/s", whileUnknown.RouteSpeed);
        Assert.Equal("between node 3 and node 7", whileUnknown.FailedHop);
        Assert.Equal(-70, whileUnknown.SignalStrength);
        Assert.Equal(firstReadTime, whileUnknown.LastReadTime);
        Assert.Equal([], Assert.IsType<int[]>(link.RepeaterNodeIds));
        Assert.Equal([1], Assert.IsType<int[]>(link.NeighborNodeIds));
        Assert.Equal("100 kbit/s", link.RouteSpeed);
        Assert.Null(link.FailedHop);
        Assert.Equal(-60, link.SignalStrength);
        Assert.Equal(secondReadTime, link.LastReadTime);
    }

    [Fact]
    public void WhenANewConnectionReadsNoRouteBeforeItHadOne_ThenThePreviousRouteIsKept()
    {
        // Arrange
        var link = CreateLink();
        var readTime = new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);
        link.Bind(CreateStatistics(route: new ZWaveRoute(ZWaveRouteKind.LastWorking, [3], ZWaveRouteSpeed.Speed40K), lastReadTime: readTime));

        // Act
        link.Bind(CreateStatistics(neighbors: [3], lastReadTime: readTime.AddHours(1)));

        // Assert
        Assert.Equal([3], Assert.IsType<int[]>(link.RepeaterNodeIds));
        Assert.Equal("40 kbit/s", link.RouteSpeed);
    }

    [Fact]
    public void WhenAConnectionThatHadARouteReadsNone_ThenTheRouteIsCleared()
    {
        // Arrange
        var link = CreateLink();
        var readTime = new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);
        link.Bind(CreateStatistics(route: new ZWaveRoute(ZWaveRouteKind.LastWorking, [3], ZWaveRouteSpeed.Speed40K), lastReadTime: readTime));

        // Act
        link.Apply(CreateStatistics(lastReadTime: readTime.AddHours(1)));

        // Assert
        Assert.Null(link.RepeaterNodeIds);
        Assert.Null(link.RouteSpeed);
        Assert.Null(link.Route);
    }

    [Fact]
    public async Task WhenTheOptionIsTurnedOffAndOnAgain_ThenLinkIsNullMeanwhileAndKeepsItsTotals()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);
        var device = hub.Devices[20];
        var link = device.Link!;
        await AsyncTestHelpers.WaitUntilAsync(() => link.TransmitCount > 0);
        var firstNode = hub.Controller!.Nodes[20];

        // Act
        hub.ReadLinkDiagnostics = false;
        await hub.ApplyConfigurationAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountConnects() == 2 && hub.IsConnected);
        var linkWhileOff = device.Link;
        var transmitCountWhileOff = link.TransmitCount;
        hub.ReadLinkDiagnostics = true;
        await hub.ApplyConfigurationAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountConnects() == 3 && hub.IsConnected);
        var thirdNode = hub.Controller.Nodes[20];

        // Assert
        // The first connection is disposed, so its counts are final.
        var firstTransmitCount = firstNode.LinkStatistics!.Value.TransmitCount;
        Assert.Null(linkWhileOff);
        Assert.Equal(firstTransmitCount, transmitCountWhileOff);
        await AsyncTestHelpers.WaitUntilAsync(
            () => link.TransmitCount == firstTransmitCount + thirdNode.LinkStatistics!.Value.TransmitCount,
            () => $"{link.TransmitCount} {firstTransmitCount} {thirdNode.LinkStatistics!.Value.TransmitCount}");
        Assert.Same(link, device.Link);
    }

    [Fact]
    public async Task WhenTheHubDoesNotReadLinkDiagnostics_ThenADeviceHasNoLinkAndNoDiagnosticFrameIsSent()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator, configure: hub => hub.ReadLinkDiagnostics = false);

        // Act
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);

        // Assert
        Assert.Null(hub.Devices[20].Link);
        Assert.DoesNotContain(simulator.Stick.ReceivedDataFrames, frame => frame.Function is FunctionId.SerialApiSetup or FunctionId.GetRoutingInfo or FunctionId.GetPriorityRoute);
    }

    [Fact]
    public async Task WhenTheStickSendsNoTransmitReport_ThenTheSignalStrengthIsUnknown()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var component = await WaitForSwitchAsync(hub, 20, 0);
        var link = hub.Devices[20].Link!;

        // Act
        await component.TurnOnAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => link.TransmitCount == hub.Controller!.Nodes[20].LinkStatistics!.Value.TransmitCount);
        Assert.Null(link.SignalStrength);
        Assert.Null(link.SignalStrengthText);
    }

    [Fact]
    public async Task WhenTheStickReportsMeasuredAndSpecialSignalValues_ThenTheLinkShowsThemAndTheRouteOfTheReport()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(3), SimulatedNodes.BinarySwitch(20)) { TransmitReport = CreateReport(0xB9) };
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var component = await WaitForSwitchAsync(hub, 20, 0);
        await WaitForSwitchAsync(hub, 3, 0);
        await WaitForConnectReadsAsync(hub);
        var link = hub.Devices[20].Link!;

        // Act
        var measured = await TurnOnAsync(simulator, hub, component, link, 0xB9);
        var saturated = await TurnOnAsync(simulator, hub, component, link, 126);
        var noSignal = await TurnOnAsync(simulator, hub, component, link, 125);
        var unavailable = await TurnOnAsync(simulator, hub, component, link, 127);

        // Assert
        Assert.Equal((-71, "-71 dBm"), measured);
        Assert.Equal((null, "Receiver saturated"), saturated);
        Assert.Equal((null, "No signal detected"), noSignal);
        Assert.Equal(noSignal, unavailable);
        Assert.Equal([3], Assert.IsType<int[]>(link.RepeaterNodeIds));
        Assert.Equal($"via {hub.Devices[3].Title}", link.Route);
    }

    [Fact]
    public void WhenBoundToANewConnection_ThenTheTotalsAddTheLastCountsOfThePreviousOne()
    {
        // Arrange
        var link = CreateLink();
        link.Bind(CreateStatistics(transmitCount: 5, failureCount: 1));
        link.Apply(CreateStatistics(transmitCount: 7, failureCount: 2));

        // Act
        link.Bind(CreateStatistics(transmitCount: 0, failureCount: 0));
        var afterBind = (link.TransmitCount, link.TransmitFailureCount);
        link.Apply(CreateStatistics(transmitCount: 3, failureCount: 1));

        // Assert
        Assert.Equal(7, afterBind.TransmitCount);
        Assert.Equal(2, afterBind.TransmitFailureCount);
        Assert.Equal(10, link.TransmitCount);
        Assert.Equal(3, link.TransmitFailureCount);
    }

    [Fact]
    public void WhenNothingIsKnownOfTheRoute_ThenItsValuesAreNull()
    {
        // Arrange
        var link = CreateLink();

        // Act
        link.Bind(CreateStatistics());

        // Assert
        Assert.Null(link.RepeaterNodeIds);
        Assert.Null(link.NeighborNodeIds);
        Assert.Null(link.RouteSpeed);
        Assert.Null(link.FailedHop);
        Assert.Null(link.LastReadTime);
        Assert.Null(link.SignalStrength);
        Assert.Null(link.SignalStrengthText);
        Assert.Null(link.LastTransmitStatus);
    }

    [Fact]
    public void WhenTheRouteIsDirectAndTheNodeHasNoNeighbors_ThenTheNodeIdsAreEmpty()
    {
        // Arrange
        var link = CreateLink();
        var readTime = new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);

        // Act
        link.Bind(CreateStatistics(route: new ZWaveRoute(ZWaveRouteKind.LastWorking, [], ZWaveRouteSpeed.Speed100K), neighbors: [], lastReadTime: readTime));

        // Assert
        Assert.Equal([], Assert.IsType<int[]>(link.RepeaterNodeIds));
        Assert.Equal([], Assert.IsType<int[]>(link.NeighborNodeIds));
        Assert.Equal("100 kbit/s", link.RouteSpeed);
        Assert.Null(link.FailedHop);
        Assert.Equal(readTime, link.LastReadTime);
    }

    [Theory]
    [InlineData(ZWaveRouteSpeed.Speed9600, "9.6 kbit/s")]
    [InlineData(ZWaveRouteSpeed.Speed40K, "40 kbit/s")]
    [InlineData(ZWaveRouteSpeed.Speed100K, "100 kbit/s")]
    [InlineData(null, null)]
    public void WhenARouteHasRepeaters_ThenTheyAreShownInOrderWithItsSpeed(ZWaveRouteSpeed? speed, string? expectedSpeed)
    {
        // Arrange
        var link = CreateLink();

        // Act
        link.Bind(CreateStatistics(route: new ZWaveRoute(ZWaveRouteKind.LastWorking, [7, 3], speed), neighbors: [3, 7, 12]));

        // Assert
        Assert.Equal([7, 3], Assert.IsType<int[]>(link.RepeaterNodeIds));
        Assert.Equal([3, 7, 12], Assert.IsType<int[]>(link.NeighborNodeIds));
        Assert.Equal(expectedSpeed, link.RouteSpeed);
    }

    [Fact]
    public void WhenAHopFailed_ThenItIsDescribed()
    {
        // Arrange
        var link = CreateLink();
        var route = new ZWaveRoute(ZWaveRouteKind.LastTransmission, [3, 7], ZWaveRouteSpeed.Speed40K) { FailedHop = (3, 7) };

        // Act
        link.Bind(CreateStatistics(route: route));

        // Assert
        Assert.Equal("between node 3 and node 7", link.FailedHop);
    }

    [Fact]
    public void WhenTheSameRouteAndNeighborsAreAppliedAgain_ThenTheArraysAreKept()
    {
        // Arrange
        var link = CreateLink();
        link.Bind(CreateStatistics(route: new ZWaveRoute(ZWaveRouteKind.LastWorking, [7], null), neighbors: [7]));
        var repeaters = link.RepeaterNodeIds;
        var neighbors = link.NeighborNodeIds;

        // Act
        link.Apply(CreateStatistics(transmitCount: 1, route: new ZWaveRoute(ZWaveRouteKind.LastWorking, [7], null), neighbors: [7]));

        // Assert
        Assert.Same(repeaters, link.RepeaterNodeIds);
        Assert.Same(neighbors, link.NeighborNodeIds);
    }

    [Fact]
    public void WhenAnObserverThrowsWhileTheRouteIsWritten_ThenTheNextStatisticsWithTheSameRouteWriteItAgain()
    {
        // Arrange
        var link = CreateLink();
        var observer = new WriteObserver(property => ReferenceEquals(property.Subject, link) && property.Name == nameof(ZWaveLinkDiagnostics.RepeaterNodeIds));
        var context = InterceptorSubjectContext.Create();
        context.WithService(() => observer, _ => false);
        ((IInterceptorSubject)link).Context.AddFallbackContext(context);
        var shouldThrow = true;
        observer.Written = () =>
        {
            if (shouldThrow)
            {
                shouldThrow = false;
                throw new InvalidOperationException("The observer failed.");
            }
        };
        var route = new ZWaveRoute(ZWaveRouteKind.LastWorking, [3], ZWaveRouteSpeed.Speed40K) { FailedHop = (3, 7) };
        link.Bind(CreateStatistics());
        var exception = Record.Exception(() => link.Apply(CreateStatistics(route: route)));
        var speedAfterFailure = link.RouteSpeed;

        // Act
        link.Apply(CreateStatistics(transmitCount: 1, route: route));

        // Assert
        Assert.IsType<InvalidOperationException>(exception);
        Assert.Null(speedAfterFailure);
        Assert.Equal([3], Assert.IsType<int[]>(link.RepeaterNodeIds));
        Assert.Equal("40 kbit/s", link.RouteSpeed);
        Assert.Equal("between node 3 and node 7", link.FailedHop);
    }

    [Theory]
    [InlineData((sbyte)-71, -71, "-71 dBm")]
    [InlineData((sbyte)126, null, "Receiver saturated")]
    [InlineData((sbyte)125, null, "No signal detected")]
    public void WhenTheSignalStrengthIsKnown_ThenItIsShownInDbmAndAsText(sbyte value, int? expectedDbm, string expectedText)
    {
        // Arrange
        var link = CreateLink();

        // Act
        link.Bind(CreateStatistics(signalStrength: new ZWaveRssi(value)));

        // Assert
        Assert.Equal(expectedDbm, link.SignalStrength);
        Assert.Equal(expectedText, link.SignalStrengthText);
    }

    [Fact]
    public void WhenARouteHasANamedAndAHiddenRepeater_ThenTheRouteAndTheNeighborsNameThem()
    {
        // Arrange
        var hub = CreateHubWithNodes([3, 7, 20], deviceNodeIds: [3, 20]);
        hub.DeviceConfigurations = new()
        {
            [3] = new ZWaveDeviceConfiguration { Name = "Hallway Plug" },
            [7] = new ZWaveDeviceConfiguration { IsHidden = true }
        };
        var link = new ZWaveLinkDiagnostics(hub);

        // Act
        link.Bind(CreateStatistics(route: new ZWaveRoute(ZWaveRouteKind.LastWorking, [3, 7], null), neighbors: [1, 3, 7, 9, 20]));

        // Assert
        Assert.Equal("via Hallway Plug (3), Node 7 (hidden)", link.Route);
        Assert.Equal("Controller, Hallway Plug (3), Node 7 (hidden), Node 9 (not in network), Node 20", link.Neighbors);
    }

    [Theory]
    [InlineData("Hallway Plug (3)", "via Hallway Plug (3)")]
    [InlineData("Plug (30)", "via Plug (30) (3)")]
    [InlineData(null, "via Node 3")]
    public void WhenTheTitleOfARepeaterAlreadyHasItsNodeId_ThenTheNodeIdIsNotRepeated(string? name, string expectedRoute)
    {
        // Arrange
        var hub = CreateHubWithNodes([3]);
        hub.DeviceConfigurations = new() { [3] = new ZWaveDeviceConfiguration { Name = name } };
        var link = new ZWaveLinkDiagnostics(hub);

        // Act
        link.Bind(CreateStatistics(route: new ZWaveRoute(ZWaveRouteKind.LastWorking, [3], null)));

        // Assert
        Assert.Equal(expectedRoute, link.Route);
    }

    [Fact]
    public void WhenARepeaterLeavesTheNetwork_ThenTheRouteSaysItIsNotInTheNetwork()
    {
        // Arrange
        var hub = CreateHubWithNodes([3, 20]);
        var link = new ZWaveLinkDiagnostics(hub);
        link.Bind(CreateStatistics(route: new ZWaveRoute(ZWaveRouteKind.LastWorking, [3], null)));
        var routeBefore = link.Route;

        // Act
        hub.Devices = hub.Devices.Where(entry => entry.Key != 3).ToDictionary();
        hub.NetworkNodeIds = [20];

        // Assert
        Assert.Equal("via Node 3", routeBefore);
        Assert.Equal("via Node 3 (not in network)", link.Route);
    }

    [Fact]
    public void WhenTheRouteIsDirectAndTheNodeHasNoNeighbors_ThenTheTextsSayDirectAndNone()
    {
        // Arrange
        var link = CreateLink();

        // Act
        link.Bind(CreateStatistics(route: new ZWaveRoute(ZWaveRouteKind.LastWorking, [], ZWaveRouteSpeed.Speed100K), neighbors: []));

        // Assert
        Assert.Equal("Direct", link.Route);
        Assert.Equal("None", link.Neighbors);
    }

    [Fact]
    public void WhenTheRouteAndTheNeighborsAreUnknown_ThenTheTextsAreNull()
    {
        // Arrange
        var link = CreateLink();

        // Act
        link.Bind(CreateStatistics());

        // Assert
        Assert.Null(link.Route);
        Assert.Null(link.Neighbors);
    }

    [Fact]
    public async Task WhenARepeaterIsRenamed_ThenTheRouteChangesToItsNewName()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(3), SimulatedNodes.BinarySwitch(7), SimulatedNodes.BinarySwitch(20));
        simulator.PriorityRoutes[20] = [20, 0x01, 3, 7, 0x00, 0x00, 0x03];
        var host = ZWaveTestHost.Create(simulator, configure: hub => hub.DeviceConfigurations = new()
        {
            [3] = new ZWaveDeviceConfiguration { Name = "Hallway Plug" },
            [7] = new ZWaveDeviceConfiguration { IsHidden = true }
        });
        var hub = host.Hub!;
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);
        var link = hub.Devices[20].Link!;
        await AsyncTestHelpers.WaitUntilAsync(() => link.Route == "via Hallway Plug (3), Node 7 (hidden)" && link.Neighbors is not null, () => link.Route);
        var neighbors = link.Neighbors;
        var routes = new ConcurrentQueue<string?>();
        using var observer = ((IInterceptorSubject)host).Context.GetPropertyChangeObservable(ImmediateScheduler.Instance).Subscribe(change =>
        {
            if (ReferenceEquals(change.Property.Subject, link) && change.Property.Name == nameof(ZWaveLinkDiagnostics.Route))
            {
                routes.Enqueue(change.GetNewValue<string?>());
            }
        });

        // Act
        await hub.Devices[3].UpdateConfigurationAsync("Kitchen Plug", isHidden: false, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal("Controller, Hallway Plug (3), Node 7 (hidden)", neighbors);
        await AsyncTestHelpers.WaitUntilAsync(() => routes.Contains("via Kitchen Plug (3), Node 7 (hidden)"), () => string.Join(" | ", routes));
        Assert.Equal("via Kitchen Plug (3), Node 7 (hidden)", link.Route);
    }

    [Fact]
    public async Task WhenADeviceReadsItsLinkDiagnostics_ThenOnlyItsRouteAndNeighborsAreReadFromTheStick()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(21));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 21, 0);
        await WaitForConnectReadsAsync(hub);
        var device = hub.Devices[20];
        var framesBefore = simulator.Stick.ReceivedDataFrames.Count;
        simulator.PriorityRoutes[20] = [20, 0x01, 21, 0x00, 0x00, 0x00, 0x03];
        var isEnabled = device.ReadLinkDiagnostics_IsEnabled;

        // Act
        await device.ReadLinkDiagnosticsAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(isEnabled);
        var frames = simulator.Stick.ReceivedDataFrames.Skip(framesBefore).ToList();
        Assert.Equal(
            [(FunctionId.GetPriorityRoute, (byte)20), (FunctionId.GetRoutingInfo, (byte)20)],
            frames.Where(frame => frame.Function is FunctionId.GetPriorityRoute or FunctionId.GetRoutingInfo).Select(frame => (frame.Function, frame.Payload[0])));
        Assert.DoesNotContain(frames, frame => frame.Function == FunctionId.SendData && frame.Payload[0] == 20);
        Assert.Equal($"via {hub.Devices[21].Title}", device.Link!.Route);
    }

    [Fact]
    public async Task WhenTheHubReadsAllLinkDiagnostics_ThenEveryDeviceIsReadOneAfterAnother()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(21));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 21, 0);
        await WaitForConnectReadsAsync(hub);
        var framesBefore = simulator.Stick.ReceivedDataFrames.Count;
        simulator.PriorityRoutes[20] = [20, 0x01, 21, 0x00, 0x00, 0x00, 0x03];
        simulator.PriorityRoutes[21] = [21, 0x01, 20, 0x00, 0x00, 0x00, 0x03];
        var isEnabled = hub.ReadAllLinkDiagnostics_IsEnabled;

        // Act
        await hub.ReadAllLinkDiagnosticsAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(isEnabled);
        Assert.Equal(
            [(FunctionId.GetPriorityRoute, (byte)20), (FunctionId.GetRoutingInfo, (byte)20), (FunctionId.GetPriorityRoute, (byte)21), (FunctionId.GetRoutingInfo, (byte)21)],
            simulator.Stick.ReceivedDataFrames.Skip(framesBefore)
                .Where(frame => frame.Function is FunctionId.GetPriorityRoute or FunctionId.GetRoutingInfo)
                .Select(frame => (frame.Function, frame.Payload[0])));
        await AsyncTestHelpers.WaitUntilAsync(
            () => hub.Devices[20].Link!.Route == $"via {hub.Devices[21].Title}" && hub.Devices[21].Link!.Route == $"via {hub.Devices[20].Title}",
            () => $"{hub.Devices[20].Link!.Route} {hub.Devices[21].Link!.Route}");
    }

    [Fact]
    public async Task WhenTheHubDoesNotReadLinkDiagnostics_ThenTheOperationsAreDisabledAndThrow()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator, configure: hub => hub.ReadLinkDiagnostics = false);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);
        var device = hub.Devices[20];

        // Act & Assert
        Assert.False(device.ReadLinkDiagnostics_IsEnabled);
        Assert.False(hub.ReadAllLinkDiagnostics_IsEnabled);
        await Assert.ThrowsAsync<InvalidOperationException>(() => device.ReadLinkDiagnosticsAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => hub.ReadAllLinkDiagnosticsAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenTheFlagIsTurnedOnBeforeTheReconnect_ThenReadAllLinkDiagnosticsFollowsTheConnection()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator, configure: hub => hub.ReadLinkDiagnostics = false);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);

        // Act
        hub.ReadLinkDiagnostics = true;

        // Assert
        Assert.False(hub.ReadAllLinkDiagnostics_IsEnabled);
        await Assert.ThrowsAsync<InvalidOperationException>(() => hub.ReadAllLinkDiagnosticsAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenTheFlagIsTurnedOffBeforeTheReconnect_ThenReadAllLinkDiagnosticsStillReadsTheConnection()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);
        await WaitForConnectReadsAsync(hub);
        var routeReadsBefore = CountRouteReads(simulator);

        // Act
        hub.ReadLinkDiagnostics = false;
        var isEnabled = hub.ReadAllLinkDiagnostics_IsEnabled;
        await hub.ReadAllLinkDiagnosticsAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(isEnabled);
        Assert.Equal(routeReadsBefore + 1, CountRouteReads(simulator));
    }

    [Fact]
    public async Task WhenTheStickIsNotConnected_ThenTheOperationsAreDisabledAndThrow()
    {
        // Arrange
        var hub = TestDevices.CreateHub();
        var device = new ZWaveDevice(hub, 20) { Link = new ZWaveLinkDiagnostics(hub) };
        hub.Devices = new() { [20] = device };

        // Act & Assert
        Assert.False(device.ReadLinkDiagnostics_IsEnabled);
        Assert.False(hub.ReadAllLinkDiagnostics_IsEnabled);
        await Assert.ThrowsAsync<InvalidOperationException>(() => device.ReadLinkDiagnosticsAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => hub.ReadAllLinkDiagnosticsAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenACommandIsNeverAcknowledged_ThenOnlyTheCommandFailureAndTheTransmitFailuresAreCounted()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var component = await WaitForSwitchAsync(hub, 20, 0);
        var link = hub.Devices[20].Link!;
        await WaitForLinkToMatchNodeAsync(hub, 20);
        var before = ReadCounts(link);
        simulator.Nodes[20].MissedAcknowledgements = 3;

        // Act
        await Assert.ThrowsAnyAsync<Exception>(() => component.TurnOnAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default));

        // Assert
        await WaitForLinkToMatchNodeAsync(hub, 20);
        var after = ReadCounts(link);
        var statistics = hub.Controller!.Nodes[20].LinkStatistics!.Value;
        Assert.Equal(before.CommandFailure + 1, after.CommandFailure);
        Assert.Equal(before.TransmitFailure + 3, after.TransmitFailure);
        Assert.Equal(before.ResponseTimeout, after.ResponseTimeout);
        Assert.Equal(before.ReceiveError, after.ReceiveError);
        Assert.Equal(before.Received, after.Received);
        Assert.Equal(statistics.CommandFailureCount, after.CommandFailure);
        Assert.Equal(statistics.TransmitFailureCount, after.TransmitFailure);
    }

    [Fact]
    public async Task WhenAGetGetsNoReport_ThenOnlyTheResponseTimeoutIsCounted()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20);
        var simulator = new SimulatedController(node);
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);
        var link = hub.Devices[20].Link!;
        await WaitForLinkToMatchNodeAsync(hub, 20);
        var before = ReadCounts(link);
        var timersBefore = simulator.Time.CountActiveTimers(ReportTimeout);
        node.DroppedAnswers = 1;

        // Act
        var get = hub.Controller!.Nodes[20].Endpoints[0].GetAsync<SwitchBinaryReport>(new SwitchBinaryGet());
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.Time.CountActiveTimers(ReportTimeout) > timersBefore);
        simulator.Time.Advance(ReportTimeout);
        var exception = await Record.ExceptionAsync(() => get.WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.IsType<ZWaveTimeoutException>(exception);
        await WaitForLinkToMatchNodeAsync(hub, 20);
        var after = ReadCounts(link);
        var statistics = hub.Controller.Nodes[20].LinkStatistics!.Value;
        Assert.Equal(before.ResponseTimeout + 1, after.ResponseTimeout);
        Assert.Equal(before.CommandFailure, after.CommandFailure);
        Assert.Equal(before.TransmitFailure, after.TransmitFailure);
        Assert.Equal(before.ReceiveError, after.ReceiveError);
        Assert.Equal(statistics.ResponseTimeoutCount, after.ResponseTimeout);
    }

    [Fact]
    public async Task WhenACrc16FrameHasAWrongChecksum_ThenTheReceivedAndTheReceiveErrorAreCounted()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);
        var link = hub.Devices[20].Link!;
        await WaitForLinkToMatchNodeAsync(hub, 20);
        var before = ReadCounts(link);
        byte[] encapsulated = [(byte)ZWaveCommandClassId.Crc16Encap, Crc16Encap.CommandId, (byte)ZWaveCommandClassId.SwitchBinary, SwitchBinaryReport.CommandId, 0xFF];
        var wrongChecksum = (ushort)(Crc16.Compute(encapsulated) ^ 0xFFFF);

        // Act
        // A good command first, so the received count rises by two and the receive error count by one.
        simulator.SendCommand(20, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.On });
        simulator.Stick.SendFrame(FrameType.Request, FunctionId.ApplicationCommandHandler,
            [0x00, 20, (byte)(encapsulated.Length + 2), .. encapsulated, (byte)(wrongChecksum >> 8), (byte)wrongChecksum]);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => hub.Controller!.Nodes[20].LinkStatistics!.Value.ReceiveErrorCount == before.ReceiveError + 1);
        await WaitForLinkToMatchNodeAsync(hub, 20);
        var after = ReadCounts(link);
        var statistics = hub.Controller!.Nodes[20].LinkStatistics!.Value;
        Assert.Equal(before.ReceiveError + 1, after.ReceiveError);
        Assert.Equal(before.Received + 2, after.Received);
        Assert.Equal(before.CommandFailure, after.CommandFailure);
        Assert.Equal(before.ResponseTimeout, after.ResponseTimeout);
        Assert.Equal(before.TransmitFailure, after.TransmitFailure);
        Assert.Equal(statistics.ReceiveErrorCount, after.ReceiveError);
        Assert.Equal(statistics.ReceivedCount, after.Received);
    }

    private static readonly TimeSpan ReportTimeout = new ZWaveControllerOptions().ReportTimeout;

    private static (long Transmit, long TransmitFailure, long Received, long CommandFailure, long ResponseTimeout, long ReceiveError) ReadCounts(ZWaveLinkDiagnostics link) =>
        (link.TransmitCount!.Value, link.TransmitFailureCount!.Value, link.ReceivedCount!.Value, link.CommandFailureCount!.Value, link.ResponseTimeoutCount!.Value, link.ReceiveErrorCount!.Value);

    private static (long Transmit, long TransmitFailure, long Received, long CommandFailure, long ResponseTimeout, long ReceiveError) ReadCounts(ZWaveLinkStatistics statistics) =>
        (statistics.TransmitCount, statistics.TransmitFailureCount, statistics.ReceivedCount, statistics.CommandFailureCount, statistics.ResponseTimeoutCount, statistics.ReceiveErrorCount);

    // Waits until the link shows all counts of the node's connection, which is the only one of the hub in these tests.
    private static Task WaitForLinkToMatchNodeAsync(ZWaveHub hub, byte nodeId) =>
        AsyncTestHelpers.WaitUntilAsync(
            () => ReadCounts(hub.Devices[nodeId].Link!) == ReadCounts(hub.Controller!.Nodes[nodeId].LinkStatistics!.Value),
            () => $"{ReadCounts(hub.Devices[nodeId].Link!)} {ReadCounts(hub.Controller!.Nodes[nodeId].LinkStatistics!.Value)}");

    private static ZWaveLinkDiagnostics CreateLink() => new(TestDevices.CreateHub());

    // A hub whose controller has node 1 and the network nodes, with a device for each of the device node IDs, by default all.
    private static ZWaveHub CreateHubWithNodes(int[] networkNodeIds, int[]? deviceNodeIds = null)
    {
        var hub = TestDevices.CreateHub();
        hub.OwnNodeId = 1;
        hub.NetworkNodeIds = networkNodeIds;
        hub.Devices = (deviceNodeIds ?? networkNodeIds).ToDictionary(nodeId => nodeId, nodeId => new ZWaveDevice(hub, (byte)nodeId));
        return hub;
    }

    // The neighbors are read last, so a device that has them has been read at the connect.
    private static Task WaitForConnectReadsAsync(ZWaveHub hub) =>
        AsyncTestHelpers.WaitUntilAsync(() => hub.Devices.Values.All(device => device.Link is { LastReadTime: not null, NeighborNodeIds: not null }));

    private static ZWaveLinkStatistics CreateStatistics(
        long transmitCount = 0,
        long failureCount = 0,
        ZWaveRssi? signalStrength = null,
        ZWaveRoute? route = null,
        ImmutableArray<byte>? neighbors = null,
        DateTimeOffset? lastReadTime = null) =>
        new(transmitCount, failureCount, 0, 0, 0, 0, null, signalStrength, route, neighbors, lastReadTime);

    // Turns the switch on with a callback that reports the given acknowledgment signal strength, waits until the link took
    // the node's counts, and returns the link's signal strength.
    private static async Task<(int? SignalStrength, string? SignalStrengthText)> TurnOnAsync(
        SimulatedController simulator, ZWaveHub hub, ZWaveSwitch component, ZWaveLinkDiagnostics link, byte ackRssi)
    {
        var transmitCountBefore = link.TransmitCount;
        simulator.TransmitReport = CreateReport(ackRssi);
        await component.TurnOnAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var node = hub.Controller!.Nodes[20];
        await AsyncTestHelpers.WaitUntilAsync(
            () => link.TransmitCount > transmitCountBefore && link.TransmitCount == node.LinkStatistics!.Value.TransmitCount,
            () => $"{link.TransmitCount} {node.LinkStatistics!.Value.TransmitCount}");
        return (link.SignalStrength, link.SignalStrengthText);
    }

    // A transmit report of a route through repeater 3 at 100 kbit/s with the given acknowledgment signal strength.
    private static byte[] CreateReport(byte ackRssi) =>
    [
        0x00, 0x03, // Transmit ticks: 30 ms.
        0x01, // Repeater count.
        ackRssi,
        0xBC, 0x7F, 0x7F, 0x7F, // Repeater RSSI: -68 dBm, then not available.
        0x00, // ACK channel.
        0x00, // TX channel.
        0x03, // Routing scheme: last working route.
        0x03, 0x00, 0x00, 0x00, // Repeaters.
        0x03, // Route speed: 100 kbit/s.
        0x01 // Routing attempts.
    ];

    private static int CountRouteReads(SimulatedController simulator) =>
        simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.GetPriorityRoute);

    private static void AssertNeverDecreases(IEnumerable<(string Name, long? Value)> counts, string name, long start)
    {
        var previous = start;
        foreach (var (_, value) in counts.Where(count => count.Name == name))
        {
            Assert.NotNull(value);
            Assert.True(value >= previous, $"{name} decreased from {previous} to {value}.");
            previous = value.Value;
        }
    }
}
