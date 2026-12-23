using System.Collections.Concurrent;
using HomeBlaze.Abstractions;
using Namotion.Devices.Wallbox.Model;
using Namotion.Devices.Wallbox.Tests.Testing;
using Namotion.Interceptor.Testing;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests.State;

/// <summary>
/// The order of the requests of a charger: a status that was requested before a command must not look like its result, and the sessions read
/// holds back no command.
/// </summary>
public class WallboxChargerRequestOrderTests
{
    [Theory]
    [InlineData("pause")]
    [InlineData("current")]
    [InlineData("lock")]
    [InlineData("reboot")]
    public async Task WhenAPollIsRunning_ThenACommandIsSentAfterIt(string command)
    {
        // Arrange
        var status = new PendingAnswer();
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(status.RequestAsync);
        var poll = charger.PollAsync(CancellationToken.None);
        await status.Requested.WaitAsync(TestTimeouts.Default);

        // Act
        var sending = TestCharger.SendAsync(charger, command, CancellationToken.None);
        var requestsDuringPoll = GetRequests(handler);
        status.Set("""{"status_id":194}""");
        await poll.WaitAsync(TestTimeouts.Default);
        await sending.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(["GET"], requestsDuringPoll);
        Assert.Equal(3, GetRequests(handler).Length);
    }

    [Fact]
    public async Task WhenAPollFailsWhileACommandWaits_ThenTheFailureIsAppliedBeforeTheStatusOfTheCommand()
    {
        // Arrange
        var pollStatus = new PendingAnswer();
        var statusReads = 0;
        var (charger, _) = await TestCharger.CreateAnsweredAsync(() =>
            Interlocked.Increment(ref statusReads) == 1 ? pollStatus.RequestAsync() : Task.FromResult("""{"status_id":182}"""));
        var connectionChanges = new ConcurrentQueue<bool>();
        charger.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(WallboxCharger.IsConnected))
            {
                connectionChanges.Enqueue(charger.IsConnected);
            }
        };
        var poll = charger.PollAsync(CancellationToken.None);
        await pollStatus.Requested.WaitAsync(TestTimeouts.Default);
        var sending = charger.PauseChargingAsync(CancellationToken.None);

        // Act
        pollStatus.Fail(new HttpRequestException("No route to host."));
        var pollException = await Record.ExceptionAsync(() => poll.WaitAsync(TestTimeouts.Default));
        await sending.WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => connectionChanges.Count == 2);

        // Assert: the status of the command writes IsConnected after its other values.
        Assert.IsType<HttpRequestException>(pollException);
        Assert.Equal([false, true], connectionChanges);
        Assert.Equal((WallboxChargerStatus.Paused, ServiceStatus.Running, null), (charger.ChargerStatus, charger.Status, charger.StatusMessage));
    }

    [Fact]
    public async Task WhenAStatusIsRead_ThenLastUpdatedIsTheTimeAtWhichItWasRequested()
    {
        // Arrange
        var status = new PendingAnswer();
        var (charger, _) = TestCharger.Create(status.RequestAsync);
        var before = DateTimeOffset.UtcNow;
        var poll = charger.PollAsync(CancellationToken.None);
        await status.Requested.WaitAsync(TestTimeouts.Default);
        var requested = DateTimeOffset.UtcNow;

        // Act
        var duringPoll = charger.LastUpdated;
        status.Set("""{"status_id":194}""");
        await poll.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Null(duringPoll);
        Assert.InRange(charger.LastUpdated!.Value, before, requested);
    }

    [Fact]
    public async Task WhenTheStatusIsReadAfterACommand_ThenLastUpdatedIsSetUnlessItFails()
    {
        // Arrange
        var isFailing = false;
        var (charger, _) = await TestCharger.CreateAnsweredAsync(() => isFailing ? throw new HttpRequestException("No route to host.") : Task.FromResult("""{"status_id":194}"""));
        var lastUpdatedValues = new ConcurrentQueue<DateTimeOffset?>();
        charger.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(WallboxCharger.LastUpdated))
            {
                lastUpdatedValues.Enqueue(charger.LastUpdated);
            }
        };

        // Act: the poll returns once every status that was read before it is applied.
        var before = DateTimeOffset.UtcNow;
        await charger.PauseChargingAsync(CancellationToken.None);
        var after = DateTimeOffset.UtcNow;
        isFailing = true;
        await charger.ResumeChargingAsync(CancellationToken.None);
        isFailing = false;
        await charger.PollAsync(CancellationToken.None);

        // Assert
        Assert.Equal(2, lastUpdatedValues.Count);
        Assert.InRange(lastUpdatedValues.First()!.Value, before, after);
        Assert.Equal(charger.LastUpdated, lastUpdatedValues.Last());
    }

    [Fact]
    public async Task WhenTheSessionsAreRead_ThenACommandDoesNotWaitForThem()
    {
        // Arrange
        var sessions = new PendingAnswer();
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(
            () => Task.FromResult("""{"status_id":194,"added_energy":1.5,"config_data":{"group_id":1,"charger_id":2}}"""),
            sessions.RequestAsync);
        var poll = charger.PollAsync(CancellationToken.None);
        await sessions.Requested.WaitAsync(TestTimeouts.Default);

        // Act
        await charger.PauseChargingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var isPolling = !poll.IsCompleted;
        var requests = GetRequests(handler);
        sessions.Set("""{"data":[{"attributes":{"energy":2000}}]}""");
        await poll.WaitAsync(TestTimeouts.Default);

        // Assert: the thread that applies the status of the command can also apply the total of the poll.
        Assert.True(isPolling);
        Assert.Equal(["GET", "GET", "POST", "GET"], requests);
        await AsyncTestHelpers.WaitUntilAsync(() => charger.TotalConsumedEnergy == CountSessionsReads(handler) * 2000m + 1500m);
    }

    [Fact]
    public async Task WhenACommandReadsAStatusWhileTheSessionsAreRead_ThenTheTotalEnergyTakesTheCurrentSessionFromTheNewerStatus()
    {
        // Arrange
        var sessions = new PendingAnswer();
        var status = """{"status_id":194,"added_energy":10,"config_data":{"group_id":1,"charger_id":2}}""";
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(
            () => Task.FromResult(status),
            sessions.RequestAsync);
        var poll = charger.PollAsync(CancellationToken.None);
        await sessions.Requested.WaitAsync(TestTimeouts.Default);
        status = """{"status_id":194,"added_energy":0.2,"config_data":{"group_id":1,"charger_id":2}}""";

        // Act
        await charger.PauseChargingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => charger.Session.AddedEnergy == 200m);
        sessions.Set("""{"data":[{"attributes":{"energy":2000}}]}""");
        await poll.WaitAsync(TestTimeouts.Default);

        // Assert: the thread that applies the status of the command can also apply the total of the poll.
        await AsyncTestHelpers.WaitUntilAsync(() => charger.TotalConsumedEnergy == CountSessionsReads(handler) * 2000m + 200m);
    }

    [Fact]
    public async Task WhenThePollIsCanceledWhileTheSessionsAreRead_ThenItIsCanceled()
    {
        // Arrange
        var sessions = new PendingAnswer();
        var (charger, _) = TestCharger.Create(
            () => Task.FromResult("""{"status_id":194,"config_data":{"group_id":1,"charger_id":2}}"""),
            sessions.RequestAsync);
        using var cancellation = new CancellationTokenSource();
        var poll = charger.PollAsync(cancellation.Token);
        await sessions.Requested.WaitAsync(TestTimeouts.Default);

        // Act
        await cancellation.CancelAsync();
        sessions.Set("""{"data":[{"attributes":{"energy":1000}}]}""");

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => poll.WaitAsync(TestTimeouts.Default));
    }

    // The sessions read sends one request per year, so an expected total from the requests holds also when the year changes during the test.
    private static int CountSessionsReads(StubHandler handler) =>
        handler.Requests.Count(request => request.Contains("/charger-charging-sessions", StringComparison.Ordinal));

    // Without the sign in, only the methods of the requests.
    private static string[] GetRequests(StubHandler handler) =>
        [.. TestCharger.GetRequestsWithoutSignIn(handler).Select(request => request.Split(' ')[0])];
}
