using System.Net;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.Shelly.Authentication;
using Namotion.Devices.Shelly.Tests.Testing;
using Namotion.Interceptor.Testing;
using Xunit;

namespace Namotion.Devices.Shelly.Tests;

public sealed class ShellyAuthenticationTests : IAsyncDisposable
{
    private const string Password = "correct";
    private const string StatusPath = "/rpc/Shelly.GetStatus";
    private const string CommandPath = "/rpc/Cover.Stop?id=0";

    private readonly FakeShellyServer _server = new() { Password = Password };
    private readonly FakeTimeProvider _timeProvider = new();
    private readonly HttpClient _client = new();

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _server.DisposeAsync();
    }

    private ShellyAuthentication CreateAuthentication(string? password = Password) =>
        new(_server.HostAddress, password, _timeProvider);

    private async Task<HttpStatusCode> SendAsync(ShellyAuthentication authentication, string path = StatusPath, bool isCommand = false)
    {
        using var response = await authentication.SendAsync(_client, path, isCommand, CancellationToken.None);
        return response.StatusCode;
    }

    private Task<ShellyAuthenticationException> AssertRefusedAsync(ShellyAuthentication authentication, bool isCommand = false) =>
        Assert.ThrowsAsync<ShellyAuthenticationException>(
            () => SendAsync(authentication, isCommand ? CommandPath : StatusPath, isCommand));

    [Theory]
    [InlineData("1.7.6")]
    [InlineData("2.0.1")]
    public async Task WhenNonceIsUsedAgain_ThenOneChallengeServesManyRequests(string version)
    {
        // Arrange
        _server.Version = version;
        var authentication = CreateAuthentication();

        // Act: more than 15 requests, so that the hexadecimal and the decimal count differ.
        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(HttpStatusCode.OK, await SendAsync(authentication));
        }

        // Assert
        Assert.Equal(1, _server.IssuedNonceCount);
        Assert.Equal(21, _server.Requests.Count);
        Assert.Contains("nc=00000014", _server.Requests[^1].Authorization);
    }

    [Fact]
    public async Task WhenManyRequestsRunConcurrently_ThenDeviceNeverSeesACountOutOfOrder()
    {
        // Arrange
        var authentication = CreateAuthentication();

        // Act
        await Parallel.ForEachAsync(
            Enumerable.Range(0, 300),
            new ParallelOptions { MaxDegreeOfParallelism = 8 },
            async (_, _) => Assert.Equal(HttpStatusCode.OK, await SendAsync(authentication)));

        // Assert
        Assert.Equal(0, _server.FailedAuthentications);
        Assert.Equal(300, _server.Executed.Count);
        Assert.InRange(_server.IssuedNonceCount, 1, 8);
    }

    [Fact]
    public async Task WhenARequestIsStillRunning_ThenAnotherOneUsesItsOwnNonce()
    {
        // Arrange
        var authentication = CreateAuthentication();
        await SendAsync(authentication);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _server.CommandGate = gate;

        // Act
        var commandTask = SendAsync(authentication, CommandPath, isCommand: true);
        await AsyncTestHelpers.WaitUntilAsync(() => _server.Executed.Contains(CommandPath));
        await SendAsync(authentication);
        var pollNonce = _server.Requests[^1].Nonce;
        gate.SetResult();
        await commandTask;

        // Assert
        Assert.NotNull(pollNonce);
        Assert.NotEqual(Assert.Single(_server.CommandRequests).Nonce, pollNonce);
    }

    [Fact]
    public async Task WhenARequestGetsNoAnswer_ThenItsNonceIsNotUsedAgain()
    {
        // Arrange
        var authentication = CreateAuthentication();
        await SendAsync(authentication);
        _server.IsCommandDroppedAfterExecution = true;

        // Act
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => SendAsync(authentication, CommandPath, isCommand: true));
        await SendAsync(authentication);

        // Assert
        var lostRequest = Assert.Single(_server.CommandRequests);
        Assert.NotNull(lostRequest.Nonce);
        Assert.DoesNotContain(_server.Requests.SkipWhile(request => request != lostRequest).Skip(1), request => request.Nonce == lostRequest.Nonce);
    }

    [Theory]
    [InlineData("1.7.6")] // rejects an expired nonce without saying that it is stale
    [InlineData("2.0.1")]
    public async Task WhenNonceIsStale_ThenCommandIsSentOnceMoreWithANewNonce(string version)
    {
        // Arrange
        _server.Version = version;
        var authentication = CreateAuthentication();
        await SendAsync(authentication);
        _server.ExpireNonces();

        // Act
        var status = await SendAsync(authentication, CommandPath, isCommand: true);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(2, _server.CommandRequests.Count);
        Assert.Contains("nc=00000002", _server.CommandRequests[0].Authorization);
        Assert.Contains("nc=00000001", _server.CommandRequests[1].Authorization);
        Assert.Single(_server.Executed, CommandPath);
    }

    [Fact]
    public async Task WhenNonceIsNearItsLifetime_ThenItIsNotUsedAgain()
    {
        // Arrange
        var authentication = CreateAuthentication();
        await SendAsync(authentication);

        // Act
        _timeProvider.Advance(TimeSpan.FromMinutes(51));
        await SendAsync(authentication);

        // Assert
        Assert.Equal(2, _server.IssuedNonceCount);
        Assert.Null(_server.Requests[2].Authorization);
        Assert.Equal(0, _server.FailedAuthentications);
    }

    [Fact]
    public async Task WhenPasswordIsWrong_ThenAttemptsStayBelowTheLockoutOfTheDevice()
    {
        // Arrange
        var authentication = CreateAuthentication("wrong");
        var attempts = new List<TimeSpan>();
        var failures = 0;

        // Act: request every second for an hour.
        for (var second = 0; second < 3600; second++)
        {
            await AssertRefusedAsync(authentication, isCommand: second % 2 == 1);
            if (_server.FailedAuthentications > failures)
            {
                failures = _server.FailedAuthentications;
                attempts.Add(TimeSpan.FromSeconds(second));
            }

            _timeProvider.Advance(TimeSpan.FromSeconds(1));
        }

        // Assert: the device starts to delay at the 11th failure within 10 minutes, counting HTTP and WebSocket.
        Assert.Equal([0, 30, 90, 210, 450], attempts.Take(5).Select(attempt => attempt.TotalSeconds));
        Assert.All(attempts, start => Assert.InRange(
            attempts.Count(attempt => attempt >= start && attempt < start + TimeSpan.FromMinutes(10)), 1, 5));
        Assert.Empty(_server.Executed);
    }

    [Fact]
    public async Task WhenPasswordIsWrong_ThenRequestIsSentOnceWithAuthenticationAndExceptionHasNoSecret()
    {
        // Arrange
        var authentication = CreateAuthentication("wrong-secret");

        // Act
        var exception = await AssertRefusedAsync(authentication, isCommand: true);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, exception.StatusCode);
        Assert.Contains("rejected the password", exception.Message);
        Assert.DoesNotContain("wrong-secret", exception.ToString());
        Assert.Equal(2, _server.CommandRequests.Count);
    }

    [Fact]
    public async Task WhenDeviceThrottles_ThenPollsPauseButACommandIsStillSentOnce()
    {
        // Arrange
        var authentication = CreateAuthentication();
        _server.ThrottleNextRequests(1);
        var exception = await AssertRefusedAsync(authentication);

        // Act
        await AssertRefusedAsync(authentication);
        var requestCount = _server.Requests.Count;
        var commandStatus = await SendAsync(authentication, CommandPath, isCommand: true);

        // Assert
        Assert.Equal(HttpStatusCode.TooManyRequests, exception.StatusCode);
        Assert.Equal(1, requestCount);
        Assert.Equal(HttpStatusCode.OK, commandStatus);
        Assert.Single(_server.Executed);

        _timeProvider.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(HttpStatusCode.OK, await SendAsync(authentication));
    }

    [Fact]
    public async Task WhenDeviceThrottlesACommand_ThenItIsNotSentAgain()
    {
        // Arrange
        var authentication = CreateAuthentication();
        await SendAsync(authentication);
        _server.ThrottleNextRequests(1);

        // Act
        await AssertRefusedAsync(authentication, isCommand: true);

        // Assert
        Assert.Single(_server.CommandRequests);
        Assert.DoesNotContain(CommandPath, _server.Executed);
    }

    [Theory]
    [InlineData("Basic realm=\"shelly\"")]
    [InlineData("Digest qop=\"auth\", realm=\"shelly\", nonce=\"abc\", algorithm=MD5")]
    public async Task WhenDeviceOffersAWeakerMethod_ThenNothingDerivedFromThePasswordIsSent(string challenge)
    {
        // Arrange
        _server.ChallengeHeader = challenge;
        var authentication = CreateAuthentication();

        // Act
        var exception = await AssertRefusedAsync(authentication);

        // Assert
        Assert.Contains("does not support", exception.Message);
        Assert.Null(Assert.Single(_server.Requests).Authorization);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // redirects a request that already carries authentication
    public async Task WhenDeviceRedirectsToAnotherHost_ThenThatHostGetsNoAuthentication(bool hasNonce)
    {
        // Arrange
        await using var otherServer = new FakeShellyServer { Password = Password };
        var authentication = CreateAuthentication();
        if (hasNonce)
        {
            await SendAsync(authentication);
        }

        _server.RedirectLocation = "http://" + otherServer.HostAddress;

        // Act
        var exception = await AssertRefusedAsync(authentication);

        // Assert
        Assert.Contains("redirected", exception.Message);
        Assert.NotEmpty(otherServer.Requests);
        Assert.DoesNotContain(otherServer.Requests, request => request.Authorization is not null);
    }

    [Fact]
    public async Task WhenNoPasswordIsSet_ThenOnlyAnUnauthorizedResponseIsTranslated()
    {
        // Arrange
        var authentication = CreateAuthentication(password: null);

        // Act
        var exception = await AssertRefusedAsync(authentication);
        _server.ThrottleNextRequests(1);
        var throttledStatus = await SendAsync(authentication);
        _server.Password = null;
        var openStatus = await SendAsync(authentication);

        // Assert
        Assert.Contains("requires a password", exception.Message);
        Assert.Equal(HttpStatusCode.TooManyRequests, throttledStatus);
        Assert.Equal(HttpStatusCode.OK, openStatus);
        Assert.DoesNotContain(_server.Requests, request => request.Authorization is not null);
    }
}
