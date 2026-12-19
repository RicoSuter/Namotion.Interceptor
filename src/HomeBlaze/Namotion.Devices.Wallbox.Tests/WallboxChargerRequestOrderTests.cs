using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.Wallbox.Tests.Testing;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests;

/// <summary>A status that was requested before a command must not look like its result.</summary>
public class WallboxChargerRequestOrderTests
{
    private const string SerialNumber = "100001";

    [Theory]
    [InlineData("pause")]
    [InlineData("current")]
    [InlineData("lock")]
    [InlineData("reboot")]
    public async Task WhenAPollIsRunning_ThenACommandIsSentAfterIt(string command)
    {
        // Arrange
        var status = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (charger, handler) = await CreateAnsweredChargerAsync(() => status.Task);
        var poll = charger.PollAsync(CancellationToken.None);

        // Act
        var sending = command switch
        {
            "pause" => charger.PauseChargingAsync(CancellationToken.None),
            "current" => charger.SetMaximumChargingCurrentAsync(10, CancellationToken.None),
            "lock" => charger.LockAsync(CancellationToken.None),
            _ => charger.RebootAsync(CancellationToken.None)
        };
        var requestsDuringPoll = GetRequests(handler);
        status.SetResult("""{"status_id":194}""");
        await poll;
        await sending;

        // Assert
        Assert.Equal(["GET"], requestsDuringPoll);
        Assert.Equal(command == "reboot" ? 2 : 3, GetRequests(handler).Length);
    }

    [Fact]
    public async Task WhenAStatusIsRead_ThenLastUpdatedIsTheTimeAtWhichItWasRequested()
    {
        // Arrange
        var status = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (charger, _) = CreateCharger(() => status.Task);
        var before = DateTimeOffset.UtcNow;
        var poll = charger.PollAsync(CancellationToken.None);
        var requested = DateTimeOffset.UtcNow;

        // Act
        var duringPoll = charger.LastUpdated;
        status.SetResult("""{"status_id":194}""");
        await poll;

        // Assert
        Assert.Null(duringPoll);
        Assert.InRange(charger.LastUpdated!.Value, before, requested);
    }

    [Fact]
    public async Task WhenTheStatusIsReadAfterACommand_ThenLastUpdatedIsSetUnlessItFails()
    {
        // Arrange
        var isFailing = false;
        var (charger, _) = await CreateAnsweredChargerAsync(() => isFailing ? throw new HttpRequestException("No route to host.") : Task.FromResult("""{"status_id":194}"""));

        // Act
        await charger.PauseChargingAsync(CancellationToken.None);
        var first = charger.LastUpdated;
        isFailing = true;
        await charger.ResumeChargingAsync(CancellationToken.None);

        // Assert
        Assert.NotNull(first);
        Assert.Equal(first, charger.LastUpdated);
    }

    [Fact]
    public async Task WhenTheSessionsAreRead_ThenACommandDoesNotWaitForThem()
    {
        // Arrange
        var sessions = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (charger, handler) = await CreateAnsweredChargerAsync(
            () => Task.FromResult("""{"status_id":194,"added_energy":1.5,"config_data":{"group_id":1,"charger_id":2}}"""), () => sessions.Task);
        var poll = charger.PollAsync(CancellationToken.None);

        // Act
        await charger.PauseChargingAsync(CancellationToken.None);
        var isPolling = !poll.IsCompleted;
        var requests = GetRequests(handler);
        sessions.SetResult("""{"data":[{"attributes":{"energy":2000}}]}""");
        await poll;

        // Assert
        Assert.True(isPolling);
        Assert.Equal(["GET", "GET", "POST", "GET"], requests);
        var years = DateTimeOffset.UtcNow.Year - 2019 + 1;
        Assert.Equal(years * 2000m + 1500m, charger.TotalConsumedEnergy);
    }

    [Fact]
    public async Task WhenTheSerialNumberChanges_ThenTheValuesOfTheFormerChargerAreGone()
    {
        // Arrange
        var (charger, _) = CreateCharger(
            () => Task.FromResult("""{"status_id":182,"max_available_power":16,"config_data":{"group_id":1,"charger_id":2,"max_charging_current":6}}"""));
        await charger.PollAsync(CancellationToken.None);
        Assert.Equal((true, 6m), (charger.IsPaused, charger.MaximumChargingCurrent));

        // Act
        charger.SerialNumber = "670000";

        // Assert
        Assert.Equal(
            (null, false, null, null, null, null),
            (charger.LastUpdated, charger.IsConnected, charger.IsPluggedIn, charger.IsPaused, charger.MaximumChargingCurrent, charger.TotalConsumedEnergy));
    }

    [Fact]
    public async Task WhenTheSerialNumberChanges_ThenTheValuesAreGoneBeforeTheNewOneIsVisible()
    {
        // Arrange
        var (charger, _) = CreateCharger(() => Task.FromResult("""{"status_id":182}"""));
        await charger.PollAsync(CancellationToken.None);
        var serialNumbers = new List<string>();
        charger.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName is nameof(WallboxCharger.LastUpdated) or nameof(WallboxCharger.IsPluggedIn))
            {
                serialNumbers.Add(charger.SerialNumber);
            }
        };

        // Act
        charger.SerialNumber = "670000";

        // Assert
        Assert.Equal([SerialNumber, SerialNumber], serialNumbers);
        Assert.Null(charger.LastUpdated);
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("resume")]
    [InlineData("current")]
    [InlineData("lock")]
    [InlineData("price")]
    [InlineData("reboot")]
    public async Task WhenTheSerialNumberChangesWhileACommandWaits_ThenTheCommandIsRefused(string command)
    {
        // Arrange
        var status = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (charger, handler) = await CreateAnsweredChargerAsync(() => status.Task);
        var poll = charger.PollAsync(CancellationToken.None);
        var sending = command switch
        {
            "pause" => charger.PauseChargingAsync(CancellationToken.None),
            "resume" => charger.ResumeChargingAsync(CancellationToken.None),
            "current" => charger.SetMaximumChargingCurrentAsync(16, CancellationToken.None),
            "lock" => charger.LockAsync(CancellationToken.None),
            "price" => charger.SetEnergyPriceAsync(0.3m, CancellationToken.None),
            _ => charger.RebootAsync(CancellationToken.None)
        };

        // Act
        charger.SerialNumber = "670000";
        status.SetResult("""{"status_id":194}""");
        await poll;
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => sending);

        // Assert
        Assert.Contains("100001", exception.Message);
        Assert.Equal(["GET"], GetRequests(handler));
    }

    [Theory]
    [InlineData("pause", false)]
    [InlineData("resume", false)]
    [InlineData("current", false)]
    [InlineData("pause", true)]
    [InlineData("resume", true)]
    [InlineData("current", true)]
    public async Task WhenTheChargerHasNotAnsweredToItsSerialNumber_ThenTheCommandIsRefused(string command, bool hasFormerAnswered)
    {
        // Arrange: whoever sends the command can have decided it for the former charger a moment ago.
        Func<Task<string>> readStatus = () => Task.FromResult("""{"status_id":194}""");
        var (charger, handler) = hasFormerAnswered ? await CreateAnsweredChargerAsync(readStatus) : CreateCharger(readStatus);
        charger.SerialNumber = "670000";
        Func<Task> send = command switch
        {
            "pause" => () => charger.PauseChargingAsync(CancellationToken.None),
            "resume" => () => charger.ResumeChargingAsync(CancellationToken.None),
            _ => () => charger.SetMaximumChargingCurrentAsync(16, CancellationToken.None)
        };

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(send);
        var requests = GetRequests(handler);
        await charger.PollAsync(CancellationToken.None);
        await send();

        // Assert
        Assert.Contains("670000 has not answered yet", exception.Message);
        Assert.Empty(requests);
        Assert.Equal(3, GetRequests(handler).Length);
    }

    [Fact]
    public async Task WhenTheSerialNumberChangesWhileACommandIsSent_ThenItReachesTheFormerCharger()
    {
        // Arrange: the cloud answers slowly.
        var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (charger, handler) = await CreateAnsweredChargerAsync(() => Task.FromResult("""{"status_id":194}"""), sendCommand: () => answer.Task);

        // Act
        var sending = charger.ResumeChargingAsync(CancellationToken.None);
        charger.SerialNumber = "670000";
        answer.SetResult("{}");
        await sending;

        // Assert
        Assert.Contains("chargers/100001/remote-action", Assert.Single(handler.Requests, request => request.StartsWith("POST", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task WhenTheSerialNumberChangesDuringAPoll_ThenItsStatusIsNotUsed()
    {
        // Arrange
        var status = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (charger, _) = CreateCharger(() => status.Task);
        var poll = charger.PollAsync(CancellationToken.None);

        // Act
        charger.SerialNumber = "670000";
        status.SetResult("""{"status_id":194}""");
        await poll;

        // Assert
        Assert.Equal((null, null), (charger.LastUpdated, charger.IsPluggedIn));
    }

    [Fact]
    public async Task WhenRequestsAreSent_ThenEachHasAShortTimeout()
    {
        // Arrange
        var handler = new StubHandler(request => request.RequestUri!.AbsoluteUri.Contains("signin") ? CreateSignIn() : "{}");
        var clientFactory = new StubHttpClientFactory(handler);
        var client = new WallboxClient(clientFactory, "user@example.com", "password");

        // Act
        await client.PauseAsync(SerialNumber, CancellationToken.None);

        // Assert
        Assert.Equal(2, clientFactory.Clients.Count);
        Assert.All(clientFactory.Clients, created => Assert.Equal(TimeSpan.FromSeconds(20), created.Timeout));
    }

    // Without the sign in, only the methods of the requests.
    private static string[] GetRequests(StubHandler handler) =>
        [.. handler.Requests.Where(request => !request.Contains("signin")).Select(request => request.Split(' ')[0])];

    private static string CreateSignIn() =>
        """{"data":{"attributes":{"token":"test-token","ttl":""" + DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeMilliseconds() + "}}}";

    private static async Task<(WallboxCharger Charger, StubHandler Handler)> CreateAnsweredChargerAsync(
        Func<Task<string>> readStatus, Func<Task<string>>? readSessions = null, Func<Task<string>>? sendCommand = null)
    {
        var (charger, handler) = CreateCharger(readStatus, readSessions, sendCommand);
        await charger.AnswerOnceAsync(new WallboxClient(new StubHttpClientFactory(handler), "user@example.com", "password"));
        return (charger, handler);
    }

    private static (WallboxCharger Charger, StubHandler Handler) CreateCharger(
        Func<Task<string>> readStatus, Func<Task<string>>? readSessions = null, Func<Task<string>>? sendCommand = null)
    {
        var signIn = CreateSignIn();
        var handler = new StubHandler(request => request.RequestUri!.AbsoluteUri switch
        {
            "https://user-api.wall-box.com/users/signin" => Task.FromResult(signIn),
            var uri when uri.Contains("/chargers/status/") => readStatus(),
            var uri when uri.Contains("/charger-charging-sessions") => readSessions?.Invoke() ?? Task.FromResult("{}"),
            _ => sendCommand?.Invoke() ?? Task.FromResult("{}")
        });
        var clientFactory = new StubHttpClientFactory(handler);
        var charger = new WallboxCharger(clientFactory, NullLogger<WallboxCharger>.Instance) { SerialNumber = SerialNumber };
        charger.SetClient(new WallboxClient(clientFactory, "user@example.com", "password"));
        return (charger, handler);
    }
}
