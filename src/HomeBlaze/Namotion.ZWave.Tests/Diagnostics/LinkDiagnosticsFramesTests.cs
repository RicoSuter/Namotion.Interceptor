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

    [Theory]
    [InlineData(1, 0x02, ZWaveRouteSpeed.Speed40K)]
    [InlineData(2, 0x02, ZWaveRouteSpeed.Speed40K)]
    [InlineData(3, 0x03, ZWaveRouteSpeed.Speed100K)]
    [InlineData(4, 0x01, ZWaveRouteSpeed.Speed9600)]
    public void WhenReportHasRepeaters_ThenTheyAreTrimmedToTheCount(byte repeaterCount, byte speed, ZWaveRouteSpeed expectedSpeed)
    {
        // Arrange
        byte[] repeaters = [7, 8, 9, 10];
        var payload = Callback(ZWaveTransmitStatus.Ok, repeaterCount, 0xB9, [0xA6, 127, 126, 125], repeaters, speed);

        // Act
        LinkDiagnosticsFrames.TryParseTransmitReport(payload, out var report);
        var route = report.ToRoute(null);

        // Assert
        Assert.Equal(repeaters[..repeaterCount], route.Repeaters.ToArray());
        Assert.Equal(expectedSpeed, route.Speed);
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
    [InlineData(0xB9)]
    [InlineData(10)]
    [InlineData(126)]
    [InlineData(125)]
    public void WhenRssiIsParsed_ThenItHasTheSignedValue(byte value)
    {
        // Act
        var rssi = LinkDiagnosticsFrames.ParseRssi(value);

        // Assert
        Assert.Equal(new ZWaveRssi((sbyte)value), rssi);
    }

    [Theory]
    [InlineData(11)]
    [InlineData(80)]
    [InlineData(124)]
    [InlineData(127)]
    public void WhenRssiIs127OrAboveTenDbmAndNoSpecialValue_ThenItIsNotAvailable(byte value)
    {
        // Act & Assert
        Assert.Null(LinkDiagnosticsFrames.ParseRssi(value));
    }

    [Theory]
    [InlineData(7, 9, true)]
    [InlineData(0, 0, false)]
    public void WhenFailedHopBytesAreRead_ThenOnlyNonZeroBytesAreAFailedHop(byte lastWorking, byte firstFailed, bool hasFailedHop)
    {
        // Arrange
        var payload = Callback(ZWaveTransmitStatus.NoAck, 1, 127, [127, 127, 127, 127], [7, 0, 0, 0], 0x02, lastWorking, firstFailed);

        // Act
        LinkDiagnosticsFrames.TryParseTransmitReport(payload, out var report);

        // Assert
        Assert.Equal(hasFailedHop ? (lastWorking, firstFailed) : null, report.FailedHop);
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
    public void WhenStatisticsHaveTheSameNeighborsInDifferentArrays_ThenTheyAreEqualAndHaveTheSameHash()
    {
        // Arrange
        var route = new ZWaveRoute([3], ZWaveRouteSpeed.Speed100K);
        var time = DateTimeOffset.UnixEpoch;
        var first = new ZWaveLinkStatistics(1, 2, 3, 4, 5, 6, ZWaveTransmitStatus.Ok, new ZWaveRssi(-70), route, (3, 7), ImmutableArray.Create<byte>(1, 3), time);
        var second = first with { Route = new ZWaveRoute([3], ZWaveRouteSpeed.Speed100K), Neighbors = ImmutableArray.Create<byte>(1, 3) };

        // Act & Assert
        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, second with { Neighbors = ImmutableArray.Create<byte>(1, 4) });
        Assert.NotEqual(first, second with { Neighbors = null });
        Assert.NotEqual(first, second with { TransmitCount = 2 });
    }

    [Theory]
    [InlineData(new byte[] { 7, 1, 3, 0, 0, 0, 2 }, new byte[] { 3 }, ZWaveRouteSpeed.Speed40K)]
    [InlineData(new byte[] { 7, 1, 0, 0, 0, 0, 3 }, new byte[0], ZWaveRouteSpeed.Speed100K)]
    public void WhenPriorityRouteIsLastWorking_ThenRepeatersAndSpeedAreRead(byte[] payload, byte[] expectedRepeaters, ZWaveRouteSpeed expectedSpeed)
    {
        // Act
        var parsed = LinkDiagnosticsFrames.TryParsePriorityRoute(payload, 7, out var route);

        // Assert
        Assert.True(parsed);
        Assert.Equal(expectedRepeaters, route!.Repeaters.ToArray());
        Assert.Equal(expectedSpeed, route.Speed);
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

    [Theory]
    [InlineData(28)]
    [InlineData(30)]
    public void WhenNeighborBitmaskIsNot29Bytes_ThenParsingFails(int length)
    {
        // Act & Assert
        Assert.False(LinkDiagnosticsFrames.TryParseNeighbors(new byte[length], out _));
    }

    [Theory]
    [InlineData(new byte[] { 0x01, 0x02 }, true)]
    [InlineData(new byte[] { 0x01, 0x01 }, false)]
    [InlineData(new byte[] { 0x01, 0x00, 0x02 }, true)]
    [InlineData(new byte[] { 0x00, 0x01 }, false)]
    public void WhenSupportedSetupCommandsAreRead_ThenTransmitReportSupportIsDetected(byte[] payload, bool supported)
    {
        // Act
        var result = LinkDiagnosticsFrames.TryParseSupportsTransmitReport(payload, out var isSupported);

        // Assert
        Assert.True(result);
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
