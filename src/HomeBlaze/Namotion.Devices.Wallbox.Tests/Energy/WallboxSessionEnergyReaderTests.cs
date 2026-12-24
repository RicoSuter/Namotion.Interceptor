using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.Wallbox.Model;
using Namotion.Devices.Wallbox.Tests.Testing;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests.Energy;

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
        // Arrange: the last read of 2026 is before the session that starts at 23:50. It is the only read after the end of 2025, so 2025 is
        // not complete yet.
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 31, 23, 40, 0, TimeSpan.Zero));
        var ranges = new ConcurrentQueue<(DateTimeOffset Start, DateTimeOffset End)>();
        var client = CreateClient(ranges, Sessions);
        var reader = new WallboxSessionEnergyReader(timeProvider);
        var totalBeforeNewYear = await reader.ReadAsync(client, Configuration, hasRunningSession: false, CancellationToken.None);
        var readsBeforeNewYear = ranges.Count;

        // Act
        timeProvider.Advance(TimeSpan.FromMinutes(40));
        var total = await reader.ReadAsync(client, Configuration, hasRunningSession: false, CancellationToken.None);

        // Assert
        Assert.Equal(3000m, totalBeforeNewYear);
        Assert.Equal(
            [
                (new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2027, 1, 1, 0, 20, 0, TimeSpan.Zero)),
                (new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero)),
                (new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero))
            ],
            ranges.Skip(readsBeforeNewYear));
        Assert.Equal(3800m, total);
    }

    [Fact]
    public async Task WhenTheFormerYearWasReadTwiceAfterItEndedWithoutARunningSession_ThenItIsNotReadAgain()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 31, 23, 40, 0, TimeSpan.Zero));
        var ranges = new ConcurrentQueue<(DateTimeOffset Start, DateTimeOffset End)>();
        var client = CreateClient(ranges, Sessions);
        var reader = new WallboxSessionEnergyReader(timeProvider);
        await reader.ReadAsync(client, Configuration, hasRunningSession: false, CancellationToken.None);
        timeProvider.Advance(TimeSpan.FromMinutes(40));
        await reader.ReadAsync(client, Configuration, hasRunningSession: false, CancellationToken.None);
        var readsAfterNewYear = ranges.Count;
        timeProvider.Advance(TimeSpan.FromMinutes(31));
        await reader.ReadAsync(client, Configuration, hasRunningSession: false, CancellationToken.None);
        var readsAfterTheSecondRead = ranges.Count;

        // Act
        timeProvider.Advance(TimeSpan.FromMinutes(31));
        var total = await reader.ReadAsync(client, Configuration, hasRunningSession: false, CancellationToken.None);

        // Assert
        var formerYear = (new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero));
        Assert.Equal(
            [(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2027, 1, 1, 0, 51, 0, TimeSpan.Zero)), formerYear],
            ranges.Skip(readsAfterNewYear).Take(readsAfterTheSecondRead - readsAfterNewYear));
        Assert.Equal(
            [(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2027, 1, 1, 1, 22, 0, TimeSpan.Zero))],
            ranges.Skip(readsAfterTheSecondRead));
        Assert.Equal(3800m, total);
    }

    [Fact]
    public async Task WhenASessionRunsAcrossNewYear_ThenTheFormerYearIsReadAgainUntilTwoReadsInARowWithoutARunningSession()
    {
        // Arrange: the session that starts at 23:50 runs past midnight, and the cloud lists it only once it finished.
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 31, 23, 40, 0, TimeSpan.Zero));
        var ranges = new ConcurrentQueue<(DateTimeOffset Start, DateTimeOffset End)>();
        var sessions = new ConcurrentQueue<(DateTimeOffset Start, decimal Energy)>(Sessions.Take(2));
        var client = CreateClient(ranges, sessions);
        var reader = new WallboxSessionEnergyReader(timeProvider);
        await reader.ReadAsync(client, Configuration, hasRunningSession: false, CancellationToken.None);
        var readsBeforeNewYear = ranges.Count;

        // Act
        timeProvider.Advance(TimeSpan.FromMinutes(40));
        var totalAfterNewYear = await reader.ReadAsync(client, Configuration, hasRunningSession: true, CancellationToken.None);
        timeProvider.Advance(TimeSpan.FromMinutes(31));
        var totalWhileRunning = await reader.ReadAsync(client, Configuration, hasRunningSession: true, CancellationToken.None);

        sessions.Enqueue(Sessions[2]);
        timeProvider.Advance(TimeSpan.FromMinutes(31));
        var totalAfterSession = await reader.ReadAsync(client, Configuration, hasRunningSession: false, CancellationToken.None);

        timeProvider.Advance(TimeSpan.FromMinutes(31));
        var totalAtTheSecondReadWithoutASession = await reader.ReadAsync(client, Configuration, hasRunningSession: false, CancellationToken.None);

        timeProvider.Advance(TimeSpan.FromMinutes(31));
        var total = await reader.ReadAsync(client, Configuration, hasRunningSession: false, CancellationToken.None);

        // Assert: the single read before New Year left 2025 incomplete, so the first read after it reads 2025 once more.
        var formerYear = (new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var yearBefore = (new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var currentYearStart = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(
            (3000m, 3000m, 3500m, 3500m, 3500m),
            (totalAfterNewYear, totalWhileRunning, totalAfterSession, totalAtTheSecondReadWithoutASession, total));
        Assert.Equal(
            [
                (currentYearStart, currentYearStart.AddMinutes(20)), formerYear, yearBefore,
                (currentYearStart, currentYearStart.AddMinutes(51)), formerYear,
                (currentYearStart, currentYearStart.AddMinutes(82)), formerYear,
                (currentYearStart, currentYearStart.AddMinutes(113)), formerYear,
                (currentYearStart, currentYearStart.AddMinutes(144))
            ],
            ranges.Skip(readsBeforeNewYear));
    }

    [Fact]
    public async Task WhenASessionRunsAgainAfterTheFirstReadAfterNewYear_ThenTheFormerYearIsCompleteOnlyAfterTwoFurtherReadsWithoutOne()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 31, 23, 40, 0, TimeSpan.Zero));
        var ranges = new ConcurrentQueue<(DateTimeOffset Start, DateTimeOffset End)>();
        var client = CreateClient(ranges, Sessions.Take(3));
        var reader = new WallboxSessionEnergyReader(timeProvider);
        await reader.ReadAsync(client, Configuration, hasRunningSession: false, CancellationToken.None);
        var readsBeforeNewYear = ranges.Count;

        // Act: no session runs at the first read after New Year, then a vehicle is plugged in again, and unplugged before the third read.
        foreach (var hasRunningSession in new[] { false, true, false, false, false })
        {
            timeProvider.Advance(TimeSpan.FromMinutes(31));
            await reader.ReadAsync(client, Configuration, hasRunningSession, CancellationToken.None);
        }

        // Assert: the single read before New Year left 2025 incomplete, so the first read after it reads 2025 once more.
        var formerYear = (new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var yearBefore = (new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var currentYearStart = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(
            [
                (currentYearStart, currentYearStart.AddMinutes(11)), formerYear, yearBefore,
                (currentYearStart, currentYearStart.AddMinutes(42)), formerYear,
                (currentYearStart, currentYearStart.AddMinutes(73)), formerYear,
                (currentYearStart, currentYearStart.AddMinutes(104)), formerYear,
                (currentYearStart, currentYearStart.AddMinutes(135))
            ],
            ranges.Skip(readsBeforeNewYear));
    }

    [Fact]
    public async Task WhenAReadAfterNewYearWithoutARunningSessionFails_ThenItDoesNotCount()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 31, 23, 40, 0, TimeSpan.Zero));
        var formerYearStart = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var ranges = new ConcurrentQueue<(DateTimeOffset Start, DateTimeOffset End)>();
        var isArmed = false;
        var client = CreateClient(ranges, Sessions, start =>
        {
            if (isArmed && start == formerYearStart)
            {
                isArmed = false;
                throw new InvalidOperationException("The request failed.");
            }
        });
        var reader = new WallboxSessionEnergyReader(timeProvider);
        await reader.ReadAsync(client, Configuration, hasRunningSession: false, CancellationToken.None);
        timeProvider.Advance(TimeSpan.FromMinutes(40));
        isArmed = true;
        var exception = await Record.ExceptionAsync(() => reader.ReadAsync(client, Configuration, hasRunningSession: false, CancellationToken.None));

        // Act
        var reads = await ReadThreeTimesWithoutARunningSessionAsync(reader, client, timeProvider, ranges);

        // Assert: the failed read stored neither 2026 as complete nor 2025, so the first further read reads 2025 once more.
        Assert.NotNull(exception);
        var formerYear = (formerYearStart, formerYearStart.AddYears(1));
        var currentYearStart = formerYearStart.AddYears(1);
        Assert.Equal([(currentYearStart, currentYearStart.AddMinutes(51)), formerYear, (formerYearStart.AddYears(-1), formerYearStart)], reads[0]);
        Assert.Equal([(currentYearStart, currentYearStart.AddMinutes(82)), formerYear], reads[1]);
        Assert.Equal([(currentYearStart, currentYearStart.AddMinutes(113))], reads[2]);
    }

    [Fact]
    public async Task WhenAReadAfterNewYearWithoutARunningSessionIsCanceled_ThenItDoesNotCount()
    {
        // Arrange: the read is canceled during its last request, which returns without observing the cancellation.
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 31, 23, 40, 0, TimeSpan.Zero));
        var formerYearStart = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var ranges = new ConcurrentQueue<(DateTimeOffset Start, DateTimeOffset End)>();
        using var cancellationTokenSource = new CancellationTokenSource();
        var isArmed = false;
        var client = CreateClient(ranges, Sessions, start =>
        {
            if (isArmed && start == formerYearStart.AddYears(-1))
            {
                isArmed = false;
                cancellationTokenSource.Cancel();
            }
        });
        var reader = new WallboxSessionEnergyReader(timeProvider);
        await reader.ReadAsync(client, Configuration, hasRunningSession: false, CancellationToken.None);
        timeProvider.Advance(TimeSpan.FromMinutes(40));
        isArmed = true;
        var exception = await Record.ExceptionAsync(() =>
            reader.ReadAsync(client, Configuration, hasRunningSession: false, cancellationTokenSource.Token));

        // Act
        var reads = await ReadThreeTimesWithoutARunningSessionAsync(reader, client, timeProvider, ranges);

        // Assert: 2026 is complete only after the second further read.
        Assert.IsAssignableFrom<OperationCanceledException>(exception);
        var formerYear = (formerYearStart, formerYearStart.AddYears(1));
        var currentYearStart = formerYearStart.AddYears(1);
        Assert.Equal([(currentYearStart, currentYearStart.AddMinutes(51)), formerYear], reads[0].Take(2));
        Assert.Equal([(currentYearStart, currentYearStart.AddMinutes(82)), formerYear], reads[1]);
        Assert.Equal([(currentYearStart, currentYearStart.AddMinutes(113))], reads[2]);
    }

    [Fact]
    public async Task WhenResetAfterAReadAfterNewYearWithoutARunningSession_ThenTheFormerYearIsCompleteOnlyAfterTwoFurtherReadsWithoutOne()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 31, 23, 40, 0, TimeSpan.Zero));
        var ranges = new ConcurrentQueue<(DateTimeOffset Start, DateTimeOffset End)>();
        var client = CreateClient(ranges, Sessions);
        var reader = new WallboxSessionEnergyReader(timeProvider);
        await reader.ReadAsync(client, Configuration, hasRunningSession: false, CancellationToken.None);
        timeProvider.Advance(TimeSpan.FromMinutes(40));
        await reader.ReadAsync(client, Configuration, hasRunningSession: false, CancellationToken.None);

        // Act
        reader.Reset();
        var reads = await ReadThreeTimesWithoutARunningSessionAsync(reader, client, timeProvider, ranges);

        // Assert: the first read after the reset requests every year again, from 2027 back to 2019.
        var formerYear = (new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var currentYearStart = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(9, reads[0].Length);
        Assert.Equal([(currentYearStart, currentYearStart.AddMinutes(82)), formerYear], reads[1]);
        Assert.Equal([(currentYearStart, currentYearStart.AddMinutes(113))], reads[2]);
    }

    // Reads three times, each 31 minutes after the former, and returns the ranges that each read requested.
    private static async Task<(DateTimeOffset Start, DateTimeOffset End)[][]> ReadThreeTimesWithoutARunningSessionAsync(
        WallboxSessionEnergyReader reader, WallboxClient client, FakeTimeProvider timeProvider,
        ConcurrentQueue<(DateTimeOffset Start, DateTimeOffset End)> ranges)
    {
        var reads = new (DateTimeOffset Start, DateTimeOffset End)[3][];
        for (var read = 0; read < reads.Length; read++)
        {
            var readsBefore = ranges.Count;
            timeProvider.Advance(TimeSpan.FromMinutes(31));
            await reader.ReadAsync(client, Configuration, hasRunningSession: false, CancellationToken.None);
            reads[read] = [.. ranges.Skip(readsBefore)];
        }

        return reads;
    }

    // onRequest runs with the start of each requested range before it is answered, and may throw to fail the request.
    private static WallboxClient CreateClient(
        ConcurrentQueue<(DateTimeOffset Start, DateTimeOffset End)> ranges, IEnumerable<(DateTimeOffset Start, decimal Energy)> sessions,
        Action<DateTimeOffset>? onRequest = null)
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
            onRequest?.Invoke(start);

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
