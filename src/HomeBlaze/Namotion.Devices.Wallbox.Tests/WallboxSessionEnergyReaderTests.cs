using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.Wallbox.Model;
using Namotion.Devices.Wallbox.Tests.Testing;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests;

public class WallboxSessionEnergyReaderTests
{
    private static readonly ChargerConfiguration Configuration = new() { GroupId = 1, ChargerId = 2 };

    // Sessions by start time; the cloud answers a read with the sessions that started in the requested range.
    private static readonly (DateTimeOffset Start, decimal Energy)[] Sessions =
    [
        (new DateTimeOffset(2025, 6, 1, 12, 0, 0, TimeSpan.Zero), 1000m),
        (new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero), 2000m),
        (new DateTimeOffset(2026, 12, 31, 23, 50, 0, TimeSpan.Zero), 500m),
        (new DateTimeOffset(2027, 1, 1, 0, 5, 0, TimeSpan.Zero), 300m)
    ];

    [Fact]
    public async Task WhenTheYearEndsAfterARead_ThenTheFormerYearIsReadAgainOverTheWholeYear()
    {
        // Arrange: the last read of 2026 is before the session that starts at 23:50.
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 31, 23, 40, 0, TimeSpan.Zero));
        var ranges = new ConcurrentQueue<(DateTimeOffset Start, DateTimeOffset End)>();
        var client = CreateClient(ranges, Sessions);
        var reader = new WallboxSessionEnergyReader(timeProvider);
        var totalBeforeNewYear = await reader.ReadAsync(client, Configuration, hasRunningSession: false, () => true, CancellationToken.None);
        var readsBeforeNewYear = ranges.Count;

        // Act
        timeProvider.Advance(TimeSpan.FromMinutes(40));
        var total = await reader.ReadAsync(client, Configuration, hasRunningSession: false, () => true, CancellationToken.None);

        // Assert
        Assert.Equal(3000m, totalBeforeNewYear);
        Assert.Equal(
            [
                (new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2027, 1, 1, 0, 20, 0, TimeSpan.Zero)),
                (new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero))
            ],
            ranges.Skip(readsBeforeNewYear));
        Assert.Equal(3800m, total);
    }

    [Fact]
    public async Task WhenTheFormerYearWasReadAfterItEnded_ThenItIsNotReadAgain()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 31, 23, 40, 0, TimeSpan.Zero));
        var ranges = new ConcurrentQueue<(DateTimeOffset Start, DateTimeOffset End)>();
        var client = CreateClient(ranges, Sessions);
        var reader = new WallboxSessionEnergyReader(timeProvider);
        await reader.ReadAsync(client, Configuration, hasRunningSession: false, () => true, CancellationToken.None);
        timeProvider.Advance(TimeSpan.FromMinutes(40));
        await reader.ReadAsync(client, Configuration, hasRunningSession: false, () => true, CancellationToken.None);
        var readsAfterNewYear = ranges.Count;

        // Act
        timeProvider.Advance(TimeSpan.FromMinutes(31));
        var total = await reader.ReadAsync(client, Configuration, hasRunningSession: false, () => true, CancellationToken.None);

        // Assert
        Assert.Equal(
            [(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2027, 1, 1, 0, 51, 0, TimeSpan.Zero))],
            ranges.Skip(readsAfterNewYear));
        Assert.Equal(3800m, total);
    }

    [Fact]
    public async Task WhenASessionRunsAcrossNewYear_ThenTheFormerYearIsReadAgainUntilNoSessionRuns()
    {
        // Arrange: the session that starts at 23:50 runs past midnight, and the cloud lists it only once it finished.
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 31, 23, 40, 0, TimeSpan.Zero));
        var ranges = new ConcurrentQueue<(DateTimeOffset Start, DateTimeOffset End)>();
        var sessions = new ConcurrentQueue<(DateTimeOffset Start, decimal Energy)>(Sessions.Take(2));
        var client = CreateClient(ranges, sessions);
        var reader = new WallboxSessionEnergyReader(timeProvider);
        await reader.ReadAsync(client, Configuration, hasRunningSession: false, () => true, CancellationToken.None);
        var readsBeforeNewYear = ranges.Count;

        // Act
        timeProvider.Advance(TimeSpan.FromMinutes(40));
        var totalAfterNewYear = await reader.ReadAsync(client, Configuration, hasRunningSession: true, () => true, CancellationToken.None);
        timeProvider.Advance(TimeSpan.FromMinutes(31));
        var totalWhileRunning = await reader.ReadAsync(client, Configuration, hasRunningSession: true, () => true, CancellationToken.None);

        sessions.Enqueue(Sessions[2]);
        timeProvider.Advance(TimeSpan.FromMinutes(31));
        var totalAfterSession = await reader.ReadAsync(client, Configuration, hasRunningSession: false, () => true, CancellationToken.None);

        timeProvider.Advance(TimeSpan.FromMinutes(31));
        var total = await reader.ReadAsync(client, Configuration, hasRunningSession: false, () => true, CancellationToken.None);

        // Assert
        var formerYear = (new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var currentYearStart = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal((3000m, 3000m, 3500m, 3500m), (totalAfterNewYear, totalWhileRunning, totalAfterSession, total));
        Assert.Equal(
            [
                (currentYearStart, currentYearStart.AddMinutes(20)), formerYear,
                (currentYearStart, currentYearStart.AddMinutes(51)), formerYear,
                (currentYearStart, currentYearStart.AddMinutes(82)), formerYear,
                (currentYearStart, currentYearStart.AddMinutes(113))
            ],
            ranges.Skip(readsBeforeNewYear));
    }

    [Fact]
    public async Task WhenARequestIsNotAllowedAnymore_ThenTheReadStopsBeforeItAndTheNextReadStartsAgain()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 31, 23, 40, 0, TimeSpan.Zero));
        var ranges = new ConcurrentQueue<(DateTimeOffset Start, DateTimeOffset End)>();
        var client = CreateClient(ranges, Sessions);
        var reader = new WallboxSessionEnergyReader(timeProvider);
        var allowedRequests = 1;

        // Act
        var stopped = await reader.ReadAsync(client, Configuration, hasRunningSession: false, () => allowedRequests-- > 0, CancellationToken.None);
        var readsOfStopped = ranges.Count;
        var total = await reader.ReadAsync(client, Configuration, hasRunningSession: false, () => true, CancellationToken.None);

        // Assert
        Assert.Null(stopped);
        Assert.Equal(1, readsOfStopped);
        Assert.Equal(3000m, total);
    }

    private static WallboxClient CreateClient(
        ConcurrentQueue<(DateTimeOffset Start, DateTimeOffset End)> ranges, IEnumerable<(DateTimeOffset Start, decimal Energy)> sessions)
    {
        var signIn = TestCharger.SignIn;
        return TestCharger.CreateClient(new StubHandler(string (request) =>
        {
            if (request.RequestUri!.AbsoluteUri == TestCharger.SignInUrl)
            {
                return signIn;
            }

            var filters = Uri.UnescapeDataString(request.RequestUri.Query);
            var start = ReadFilter(filters, "gte");
            var end = ReadFilter(filters, "lt");
            ranges.Enqueue((start, end));

            var energies = sessions
                .Where(session => session.Start >= start && session.Start < end)
                .Select(session => "{\"attributes\":{\"energy\":" + session.Energy.ToString(CultureInfo.InvariantCulture) + "}}");
            return "{\"data\":[" + string.Join(",", energies) + "]}";
        }));
    }

    private static DateTimeOffset ReadFilter(string filters, string filterOperator)
    {
        var match = Regex.Match(filters, "\"field\":\"start_time\",\"operator\":\"" + filterOperator + "\",\"value\":(\\d+)");
        return DateTimeOffset.FromUnixTimeSeconds(long.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture));
    }
}
