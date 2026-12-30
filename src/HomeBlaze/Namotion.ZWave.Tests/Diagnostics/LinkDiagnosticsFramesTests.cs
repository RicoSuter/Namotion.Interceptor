using System.Collections.Immutable;
using Namotion.ZWave.Diagnostics;

namespace Namotion.ZWave.Tests.Diagnostics;

public class LinkDiagnosticsFramesTests
{
    // Callback ID, status, then the report: ticks 0x0102, repeater count, ACK RSSI, four repeater RSSI, ACK and TX channel,
    // routing scheme, four repeaters, speed, routing attempts.
    private static byte[] Callback(ZWaveTransmitStatus status, byte repeaterCount, byte ackRssi, byte[] repeaterRssi, byte[] repeaters, byte speed, params byte[] failedHop)
        => [0x05, (byte)status, 0x01, 0x02, repeaterCount, ackRssi, .. repeaterRssi, 0x00, 0x00, 0x03, .. repeaters, speed, 0x01, .. failedHop];

    [Fact]
    public void WhenReportHasNoRepeaters_ThenRouteIsDirect()
    {
        // Arrange
        var payload = Callback(ZWaveTransmitStatus.Ok, 0, 0xB9, [127, 127, 127, 127], [0, 0, 0, 0], 0x03);

        // Act
        var parsed = LinkDiagnosticsFrames.TryParseTransmitReport(payload, out var report);
        var route = report.ToRoute(null);

        // Assert
        Assert.True(parsed);
        Assert.Equal(new ZWaveRssi(-71), report.AckRssi);
        Assert.True(route.Repeaters.IsEmpty);
        Assert.Equal(ZWaveRouteSpeed.Speed100K, route.Speed);
        Assert.Null(report.FailedHop);
    }

    [Fact]
    public void WhenReportHasOneRepeater_ThenRepeatersAreTrimmedToTheCount()
    {
        // Arrange
        var payload = Callback(ZWaveTransmitStatus.Ok, 1, 0xB9, [0xA6, 0xA7, 0xA8, 0xA9], [7, 8, 9, 10], 0x02);

        // Act
        LinkDiagnosticsFrames.TryParseTransmitReport(payload, out var report);
        var route = report.ToRoute(null);

        // Assert
        Assert.Equal(new byte[] { 7 }, route.Repeaters.ToArray());
        Assert.Equal(ZWaveRouteSpeed.Speed40K, route.Speed);
    }

    [Fact]
    public void WhenReportHasThreeRepeaters_ThenRepeatersAreTrimmedToTheCount()
    {
        // Arrange
        var payload = Callback(ZWaveTransmitStatus.Ok, 3, 0xB9, [0xA6, 0xA7, 0xA8, 127], [7, 8, 9, 10], 0x03);

        // Act
        LinkDiagnosticsFrames.TryParseTransmitReport(payload, out var report);
        var route = report.ToRoute(null);

        // Assert
        Assert.Equal(new byte[] { 7, 8, 9 }, route.Repeaters.ToArray());
        Assert.Equal(ZWaveRouteSpeed.Speed100K, route.Speed);
    }

    [Fact]
    public void WhenReportHasFourRepeaters_ThenAllAreRead()
    {
        // Arrange
        var payload = Callback(ZWaveTransmitStatus.Ok, 4, 0xB9, [0xA6, 127, 126, 125], [7, 8, 9, 10], 0x01);

        // Act
        LinkDiagnosticsFrames.TryParseTransmitReport(payload, out var report);
        var route = report.ToRoute(null);

        // Assert
        Assert.Equal(new byte[] { 7, 8, 9, 10 }, route.Repeaters.ToArray());
        Assert.Equal(ZWaveRouteSpeed.Speed9600, route.Speed);
    }

    [Fact]
    public void WhenReportIsShorterThan17Bytes_ThenItIsIgnored()
    {
        // Arrange
        var payload = Callback(ZWaveTransmitStatus.Ok, 0, 0xB9, [127, 127, 127, 127], [0, 0, 0, 0], 0x03)[..18];

        // Act
        var parsed = LinkDiagnosticsFrames.TryParseTransmitReport(payload, out _);

        // Assert
        Assert.False(parsed);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(255)]
    public void WhenRepeaterCountIsAboveFour_ThenItIsIgnored(byte repeaterCount)
    {
        // Arrange
        var payload = Callback(ZWaveTransmitStatus.Ok, repeaterCount, 0xB9, [127, 127, 127, 127], [7, 8, 9, 10], 0x03);

        // Act & Assert
        Assert.False(LinkDiagnosticsFrames.TryParseTransmitReport(payload, out _));
    }

    [Fact]
    public void WhenReportHasExactly17Bytes_ThenItIsRead()
    {
        // Arrange
        var payload = Callback(ZWaveTransmitStatus.Ok, 0, 0xB9, [127, 127, 127, 127], [0, 0, 0, 0], 0x03);

        // Act
        var parsed = LinkDiagnosticsFrames.TryParseTransmitReport(payload, out var report);

        // Assert
        Assert.Equal(19, payload.Length);
        Assert.True(parsed);
        Assert.Null(report.FailedHop);
    }

    [Theory]
    [InlineData(ZWaveTransmitStatus.Fail)]
    [InlineData(ZWaveTransmitStatus.NotIdle)]
    [InlineData(ZWaveTransmitStatus.NoRoute)]
    public void WhenStatusIsNeitherOkNorNoAck_ThenItIsIgnored(ZWaveTransmitStatus status)
    {
        // Arrange
        var payload = Callback(status, 0, 0xB9, [127, 127, 127, 127], [0, 0, 0, 0], 0x03);

        // Act & Assert
        Assert.False(LinkDiagnosticsFrames.TryParseTransmitReport(payload, out _));
    }

    [Fact]
    public void WhenStatusIsNoAck_ThenRepeatersAndSpeedAreKeptAndAcknowledgmentFieldsAreNot()
    {
        // Arrange
        var payload = Callback(ZWaveTransmitStatus.NoAck, 2, 0xB9, [0xA6, 0xA7, 127, 127], [7, 8, 0, 0], 0x02);

        // Act
        var parsed = LinkDiagnosticsFrames.TryParseTransmitReport(payload, out var report);
        var route = report.ToRoute(null);

        // Assert
        Assert.True(parsed);
        Assert.Null(report.AckRssi);
        Assert.Equal(new byte[] { 7, 8 }, route.Repeaters.ToArray());
        Assert.Equal(ZWaveRouteSpeed.Speed40K, route.Speed);
    }

    [Theory]
    [InlineData(0xB9, -71, false, false)]
    [InlineData(10, 10, false, false)]
    [InlineData(126, null, true, false)]
    [InlineData(125, null, false, true)]
    public void WhenRssiIsParsed_ThenSpecialValuesAreRecognized(byte value, int? dbm, bool saturated, bool noSignal)
    {
        // Act
        var rssi = LinkDiagnosticsFrames.ParseRssi(value);

        // Assert
        Assert.NotNull(rssi);
        Assert.Equal(dbm, rssi.Value.Dbm);
        Assert.Equal(saturated, rssi.Value.IsReceiverSaturated);
        Assert.Equal(noSignal, rssi.Value.IsNoSignalDetected);
    }

    [Fact]
    public void WhenRssiIs127_ThenItIsNotAvailable()
    {
        // Act & Assert
        Assert.Null(LinkDiagnosticsFrames.ParseRssi(127));
    }

    [Theory]
    [InlineData(11)]
    [InlineData(80)]
    [InlineData(124)]
    public void WhenRssiIsAboveTenDbmAndNoSpecialValue_ThenItIsNotAvailable(byte value)
    {
        // Act & Assert
        Assert.Null(LinkDiagnosticsFrames.ParseRssi(value));
    }

    [Fact]
    public void WhenFailedHopBytesAreNonZero_ThenFailedHopIsRead()
    {
        // Arrange
        var payload = Callback(ZWaveTransmitStatus.NoAck, 1, 127, [127, 127, 127, 127], [7, 0, 0, 0], 0x02, 7, 9);

        // Act
        LinkDiagnosticsFrames.TryParseTransmitReport(payload, out var report);

        // Assert
        Assert.Equal(((byte)7, (byte)9), report.FailedHop);
    }

    [Fact]
    public void WhenFailedHopBytesAreZero_ThenThereIsNoFailedHop()
    {
        // Arrange
        var payload = Callback(ZWaveTransmitStatus.NoAck, 1, 127, [127, 127, 127, 127], [7, 0, 0, 0], 0x02, 0, 0);

        // Act
        LinkDiagnosticsFrames.TryParseTransmitReport(payload, out var report);

        // Assert
        Assert.Null(report.FailedHop);
    }

    [Fact]
    public void WhenSpeedByteHasOtherBitsSet_ThenOnlyTheLowThreeBitsCount()
    {
        // Arrange
        var payload = Callback(ZWaveTransmitStatus.Ok, 0, 127, [127, 127, 127, 127], [0, 0, 0, 0], 0x63);

        // Act
        LinkDiagnosticsFrames.TryParseTransmitReport(payload, out var report);

        // Assert
        Assert.Equal(ZWaveRouteSpeed.Speed100K, report.Speed);
    }

    [Fact]
    public void WhenRouteIsUnchanged_ThenToRouteReturnsTheCurrentInstance()
    {
        // Arrange
        var payload = Callback(ZWaveTransmitStatus.Ok, 2, 0xB9, [0xA6, 0xA7, 127, 127], [7, 8, 0, 0], 0x02);
        LinkDiagnosticsFrames.TryParseTransmitReport(payload, out var report);
        var current = report.ToRoute(null);

        // Act
        var same = report.ToRoute(current);
        var other = Callback(ZWaveTransmitStatus.Ok, 2, 0xB9, [0xA6, 0xA7, 127, 127], [7, 9, 0, 0], 0x02);
        LinkDiagnosticsFrames.TryParseTransmitReport(other, out var otherReport);
        var changed = otherReport.ToRoute(current);

        // Assert
        Assert.Same(current, same);
        Assert.NotSame(current, changed);
        Assert.NotEqual(current, changed);
    }

    [Fact]
    public void WhenRoutesHaveTheSameContent_ThenTheyAreEqual()
    {
        // Arrange
        var first = new ZWaveRoute([3, 4], ZWaveRouteSpeed.Speed40K);
        var second = new ZWaveRoute([3, 4], ZWaveRouteSpeed.Speed40K);

        // Act & Assert
        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, second with { Repeaters = [3, 5] });
    }

    [Fact]
    public void WhenPriorityRouteIsLastWorking_ThenRepeatersAndSpeedAreRead()
    {
        // Act
        var parsed = LinkDiagnosticsFrames.TryParsePriorityRoute([7, 1, 3, 0, 0, 0, 2], 7, out var route);

        // Assert
        Assert.True(parsed);
        Assert.Equal(new byte[] { 3 }, route!.Repeaters.ToArray());
        Assert.Equal(ZWaveRouteSpeed.Speed40K, route.Speed);
    }

    [Fact]
    public void WhenAReadRouteAndAReportedRouteHaveTheSameRepeatersAndSpeed_ThenTheyAreEqual()
    {
        // Arrange
        var payload = Callback(ZWaveTransmitStatus.NoAck, 2, 127, [127, 127, 127, 127], [3, 4, 0, 0], 0x02, 3, 4);
        LinkDiagnosticsFrames.TryParseTransmitReport(payload, out var report);

        // Act
        LinkDiagnosticsFrames.TryParsePriorityRoute([7, 0x10, 3, 0, 4, 0, 2], 7, out var read);
        var reported = report.ToRoute(read);

        // Assert
        Assert.Equal(read, reported);
        Assert.Same(read, reported);
    }

    [Fact]
    public void WhenPriorityRouteHasKindNone_ThenThereIsNoRoute()
    {
        // Act
        var parsed = LinkDiagnosticsFrames.TryParsePriorityRoute([7, 0], 7, out var route);

        // Assert
        Assert.True(parsed);
        Assert.Null(route);
    }

    [Fact]
    public void WhenPriorityRouteHasNoRepeaters_ThenItIsDirect()
    {
        // Act
        var parsed = LinkDiagnosticsFrames.TryParsePriorityRoute([7, 1, 0, 0, 0, 0, 3], 7, out var route);

        // Assert
        Assert.True(parsed);
        Assert.True(route!.Repeaters.IsEmpty);
        Assert.Equal(ZWaveRouteSpeed.Speed100K, route.Speed);
    }

    [Fact]
    public void WhenPriorityRouteIsForAnotherNodeOrKindIsUnknownOrTooShort_ThenParsingFails()
    {
        // Act & Assert
        Assert.False(LinkDiagnosticsFrames.TryParsePriorityRoute([8, 1, 0, 0, 0, 0, 3], 7, out _));
        Assert.False(LinkDiagnosticsFrames.TryParsePriorityRoute([7, 5, 0, 0, 0, 0, 3], 7, out _));
        Assert.False(LinkDiagnosticsFrames.TryParsePriorityRoute([7, 1, 0, 0, 0, 3], 7, out _));
    }

    [Fact]
    public void WhenRequestsAreBuilt_ThenTheyHaveTheDocumentedBytes()
    {
        // Act & Assert
        Assert.Equal([7], LinkDiagnosticsFrames.GetPriorityRouteRequest(7));
        Assert.Equal([7, 0, 0], LinkDiagnosticsFrames.GetRoutingInfoRequest(7));
        Assert.Equal([1], LinkDiagnosticsFrames.GetSupportedSetupCommandsRequest);
        Assert.Equal([2, 0xFF], LinkDiagnosticsFrames.EnableTransmitReportRequest);
    }

    [Fact]
    public void WhenNeighborBitmaskIs29Bytes_ThenNodeIdsAreRead()
    {
        // Arrange
        var payload = new byte[29];
        payload[0] = 0b0000_0001;
        payload[1] = 0b0000_0001;

        // Act
        var parsed = LinkDiagnosticsFrames.TryParseNeighbors(payload, out var neighbors);

        // Assert
        Assert.True(parsed);
        Assert.Equal(new byte[] { 1, 9 }, neighbors.ToArray());
    }

    [Fact]
    public void WhenNeighborBitmaskIs28Bytes_ThenParsingFails()
    {
        // Act & Assert
        Assert.False(LinkDiagnosticsFrames.TryParseNeighbors(new byte[28], out _));
    }

    [Theory]
    [InlineData(new byte[] { 0x01, 0x02 }, true, true)]
    [InlineData(new byte[] { 0x01, 0x01 }, true, false)]
    [InlineData(new byte[] { 0x01, 0x00, 0x02 }, true, true)]
    [InlineData(new byte[] { 0x00, 0x01 }, true, false)]
    public void WhenSupportedSetupCommandsAreRead_ThenTransmitReportSupportIsDetected(byte[] payload, bool parsed, bool supported)
    {
        // Act
        var result = LinkDiagnosticsFrames.TryParseSupportsTransmitReport(payload, out var isSupported);

        // Assert
        Assert.Equal(parsed, result);
        Assert.Equal(supported, isSupported);
    }

    [Fact]
    public void WhenEnableResponseIsRead_ThenNonZeroStatusMeansEnabled()
    {
        // Act & Assert
        Assert.True(LinkDiagnosticsFrames.IsTransmitReportEnabled([0x02, 0x01]));
        Assert.False(LinkDiagnosticsFrames.IsTransmitReportEnabled([0x02, 0x00]));
    }
}
