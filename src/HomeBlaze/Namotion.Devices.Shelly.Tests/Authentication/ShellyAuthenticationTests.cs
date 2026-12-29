using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.Shelly.Authentication;
using Namotion.Devices.Shelly.Tests.Testing;
using Namotion.Interceptor.Testing;
using Xunit;

namespace Namotion.Devices.Shelly.Tests.Authentication;

public sealed class ShellyAuthenticationTests : IAsyncLifetime
{
    private const string Password = "correct";
    private const string StatusPath = "/rpc/Shelly.GetStatus";
    private const string CommandPath = "/rpc/Cover.Stop?id=0";
    private const string RpcBody = """{"id":1,"method":"Script.Stop","params":{"id":1}}""";

    private readonly FakeShellyServer _server = new() { Password = Password };
    private readonly FakeTimeProvider _timeProvider = new();
    private readonly HttpClient _client = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _server.DisposeAsync();
    }

    private ShellyAuthentication CreateAuthentication(string? password = Password) =>
        new(_server.HostAddress, password, _timeProvider);

    private async Task<HttpStatusCode> SendAsync(ShellyAuthentication authentication, string path = StatusPath, bool isCommand = false)
    {
        using var response = isCommand
            ? await authentication.SendCommandAsync(
                path, path == CommandPath ? ShellyRequestKind.Stop : ShellyRequestKind.Command, null, CancellationToken.None)
            : await authentication.SendPollAsync(_client, path, CancellationToken.None);
        return response.StatusCode;
    }

    private async Task<HttpStatusCode> SendRpcAsync(ShellyAuthentication authentication, ShellyRequestKind kind = ShellyRequestKind.Command)
    {
        using var response = await authentication.SendRpcAsync(_client, Encoding.UTF8.GetBytes(RpcBody), kind, CancellationToken.None);
        return response.StatusCode;
    }

    private Task<ShellyAuthenticationException> AssertRefusedAsync(ShellyAuthentication authentication, ShellyRequestKind kind) =>
        kind == ShellyRequestKind.Command
            ? Assert.ThrowsAsync<ShellyAuthenticationException>(() => SendAsync(authentication, "/rpc/Cover.Open?id=0", isCommand: true))
            : AssertRefusedAsync(authentication, isCommand: kind == ShellyRequestKind.Stop);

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
        Assert.Equal([0, 30, 330, 630, 930], attempts.Take(5).Select(attempt => attempt.TotalSeconds));
        Assert.All(attempts, start => Assert.InRange(
            attempts.Count(attempt => attempt >= start && attempt < start + TimeSpan.FromMinutes(10)), 1, 3));
        Assert.Empty(_server.Executed);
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

    [Fact]
    public async Task WhenAuthenticatedPollGetsNoAnswer_ThenItIsRepeatedOnceWithANewNonce()
    {
        // Arrange: .NET would silently send the same count again, which the device rejects as a replay.
        var authentication = CreateAuthentication();
        _server.DropNextAuthenticatedPolls(1);

        // Act
        var status = await SendAsync(authentication);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(0, _server.FailedAuthentications);
        Assert.Equal(2, _server.Requests.Where(request => request.Nonce is not null).Select(request => request.Nonce).Distinct().Count());
        Assert.Equal(4, _server.Requests.Count);
    }

    [Fact]
    public async Task WhenAuthenticatedPollGetsNoAnswerTwice_ThenItFailsAndStopStillWorks()
    {
        // Arrange
        var authentication = CreateAuthentication();
        _server.DropNextAuthenticatedPolls(2);

        // Act
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => SendAsync(authentication));
        var stopStatus = await SendAsync(authentication, CommandPath, isCommand: true);

        // Assert
        Assert.Equal(HttpStatusCode.OK, stopStatus);
        Assert.Equal(4, _server.Requests.Count(request => !request.IsCommand));
        Assert.Equal(0, _server.FailedAuthentications);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(Password)]
    public async Task WhenACommandTimesOut_ThenItIsNotRepeated(string? password)
    {
        // Arrange: only the timeout of the client ends the request, so a repeat could still be sent.
        _server.Password = password;
        _server.CommandGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var client = new HttpClient(ShellyHttpClient.CreateHandler(password is not null)) { Timeout = TimeSpan.FromSeconds(1) };
        var authentication = new ShellyAuthentication(_server.HostAddress, password, _timeProvider, client);

        // Act
        await Assert.ThrowsAsync<TaskCanceledException>(() => SendAsync(authentication, CommandPath, isCommand: true));

        // Assert
        await Assert.ThrowsAsync<TimeoutException>(() => AsyncTestHelpers.WaitUntilAsync(
            () => _server.Executed.Count > 1, TimeSpan.FromMilliseconds(500)));
        Assert.Equal([CommandPath], _server.Executed);
    }

    [Fact]
    public async Task WhenACommandIsSupersededWhileItConnects_ThenItIsNotSentAgain()
    {
        // Arrange: the second connection is slow, for example because its first packet is lost.
        var isConnecting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var connectGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var connections = 0;
        using var handler = ShellyHttpClient.CreateHandler(hasPassword: true);
        handler.ConnectCallback = async (context, cancellationToken) =>
        {
            if (Interlocked.Increment(ref connections) == 2)
            {
                isConnecting.SetResult();
                await connectGate.Task.WaitAsync(cancellationToken);
            }

            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
            await socket.ConnectAsync(context.DnsEndPoint, cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        };
        using var client = new HttpClient(handler);
        var authentication = new ShellyAuthentication(_server.HostAddress, Password, _timeProvider, client);
        var isSuperseded = false;

        // Act
        var openTask = authentication.SendCommandAsync(
            "/rpc/Cover.Open?id=0", ShellyRequestKind.Command, () => Volatile.Read(ref isSuperseded), CancellationToken.None);
        await isConnecting.Task.WaitAsync(TestTimeouts.Default);
        Volatile.Write(ref isSuperseded, true);
        await SendAsync(authentication, CommandPath, isCommand: true);
        connectGate.SetResult();
        var exception = await Assert.ThrowsAsync<ShellyAuthenticationException>(() => openTask);

        // Assert
        Assert.Contains("newer command", exception.Message);
        Assert.Equal([CommandPath], _server.Executed);
        Assert.Null(_server.CommandRequests.Single(request => request.Target == "/rpc/Cover.Open?id=0").Authorization);
    }

    [Fact]
    public async Task WhenThePasswordIsRejectedWhileACommandConnects_ThenTheCommandIsNotSent()
    {
        // Arrange: the command has an idle nonce and a slow connection.
        var isConnecting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var connectGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var connections = 0;
        using var handler = ShellyHttpClient.CreateHandler(hasPassword: true);
        handler.ConnectCallback = async (context, cancellationToken) =>
        {
            if (Interlocked.Increment(ref connections) == 3)
            {
                isConnecting.SetResult();
                await connectGate.Task.WaitAsync(cancellationToken);
            }

            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
            await socket.ConnectAsync(context.DnsEndPoint, cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        };
        using var client = new HttpClient(handler);
        var authentication = new ShellyAuthentication(_server.HostAddress, Password, _timeProvider, client);
        await SendAsync(authentication);

        // Act
        var commandTask = SendAsync(authentication, "/rpc/Cover.Open?id=0", isCommand: true);
        await isConnecting.Task.WaitAsync(TestTimeouts.Default);
        _server.Password = "changed on the device";
        await AssertRefusedAsync(authentication);
        connectGate.SetResult();
        var exception = await Assert.ThrowsAsync<ShellyAuthenticationException>(() => commandTask);

        // Assert
        Assert.Contains("rejected the password", exception.Message);
        Assert.Empty(_server.CommandRequests);
        Assert.Equal(1, _server.FailedAuthentications);
    }

    [Fact]
    public async Task WhenOtherCommandsWaitForTheirAnswers_ThenStopDoesNotWait()
    {
        // Arrange: without its limit, a stop that waited for the commands would never be sent.
        var authentication = new ShellyAuthentication(_server.HostAddress, Password, _timeProvider)
        {
            MaximumStopDelay = Timeout.InfiniteTimeSpan
        };
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _server.CommandGate = gate;
        var commands = Enumerable.Range(0, 4).Select(i => SendAsync(authentication, $"/rpc/Cover.Open?id={i}", isCommand: true)).ToArray();
        await AsyncTestHelpers.WaitUntilAsync(() => _server.Executed.Count == 2 && _server.IssuedNonceCount == 4);
        _server.CommandGate = null;

        // Act
        var status = await SendAsync(authentication, CommandPath, isCommand: true).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.All(commands, command => Assert.False(command.IsCompleted));
        gate.SetResult();
        await Task.WhenAll(commands);
    }

    [Fact]
    public async Task WhenAnotherStopGetsNoAnswer_ThenStopWaitsOnlyBriefly()
    {
        // Arrange: without idle nonces, both answer a challenge. The gate stays closed, so the first stop never ends.
        var authentication = CreateAuthentication();
        _server.CommandGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstTask = SendAsync(authentication, CommandPath, isCommand: true);
        await AsyncTestHelpers.WaitUntilAsync(() => _server.Executed.Count == 1);
        var gate = _server.CommandGate;
        _server.CommandGate = null;

        // Act
        var status = await SendAsync(authentication, CommandPath, isCommand: true);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.False(firstTask.IsCompleted);
        gate.SetResult();
        await firstTask;
    }

    [Fact]
    public async Task WhenTheFirstSendOfACommandIsSupersededWhileItConnects_ThenItIsNotSentAndItsNonceIsKept()
    {
        // Arrange: an idle nonce, so that the first send is already authenticated.
        var authentication = CreateAuthentication();
        await SendAsync(authentication);

        // Act
        var exception = await Assert.ThrowsAsync<ShellyAuthenticationException>(() => authentication.SendCommandAsync(
            "/rpc/Cover.Open?id=0", ShellyRequestKind.Command, () => true, CancellationToken.None));
        await SendAsync(authentication);

        // Assert
        Assert.Contains("newer command", exception.Message);
        Assert.Empty(_server.CommandRequests);
        Assert.Equal(1, _server.IssuedNonceCount);
        Assert.Equal(0, _server.FailedAuthentications);
    }

    [Fact]
    public async Task WhenACommandIsSupersededBeforeItsAnswer_ThenItsNonceIsUsedByTheNextRequest()
    {
        // Arrange
        var authentication = CreateAuthentication();

        // Act
        await Assert.ThrowsAsync<ShellyAuthenticationException>(() => authentication.SendCommandAsync(
            "/rpc/Cover.Open?id=0", ShellyRequestKind.Command, () => _server.IssuedNonceCount > 0, CancellationToken.None));
        await SendAsync(authentication);

        // Assert
        Assert.Single(_server.CommandRequests);
        Assert.Equal(1, _server.IssuedNonceCount);
    }

    [Fact]
    public async Task WhenAProbeGetsAnErrorWithoutAuthentication_ThenThePasswordStaysRejected()
    {
        // Arrange
        var authentication = CreateAuthentication("wrong");
        await AssertRefusedAsync(authentication);
        _timeProvider.Advance(TimeSpan.FromSeconds(30));

        // Act
        _server.IsUnavailable = true;
        var status = await SendAsync(authentication);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.NotNull(authentication.HttpPause.Rejection);
    }

    [Fact]
    public async Task WhenTheAnswerIsRejectedWithoutAChallenge_ThenThePasswordCountsAsRejected()
    {
        // Arrange
        var authentication = CreateAuthentication("wrong");
        _server.ChallengeHeaderAfterFailure = "Basic realm=\"shelly\"";

        // Act
        var exception = await AssertRefusedAsync(authentication);

        // Assert
        Assert.Contains("rejected the password", exception.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(Password)]
    public async Task WhenAPooledConnectionClosesAsACommandIsSent_ThenTheCommandStillArrives(string? password)
    {
        // Arrange
        _server.Password = password;
        _server.IsReusedConnectionClosed = true;
        var authentication = CreateAuthentication(password);

        // Act
        var first = await SendAsync(authentication, "/rpc/Cover.Open?id=0", isCommand: true);
        var second = await SendAsync(authentication, CommandPath, isCommand: true);

        // Assert
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK], [first, second]);
        Assert.Equal(["/rpc/Cover.Open?id=0", CommandPath], _server.Executed);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(12)]
    public async Task WhenPasswordIsWrongAndRequestsAreConcurrent_ThenFailuresStayBelowTheLockoutOfTheDevice(int concurrency)
    {
        // Arrange
        var authentication = CreateAuthentication("wrong");

        // Act & Assert
        await AssertFailuresOfAnHourAsync(authentication, concurrency);
    }

    [Fact]
    public async Task WhenPasswordChangesOnTheDeviceWhileNoncesAreIdle_ThenFailuresStayBelowTheLockoutOfTheDevice()
    {
        // Arrange: a burst leaves as many idle nonces as possible.
        var authentication = CreateAuthentication();
        _server.CommandGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var burst = new[] { CommandPath, "/rpc/Cover.Open?id=1", "/rpc/Cover.Open?id=2" }
            .Select(path => SendAsync(authentication, path, isCommand: true)).ToArray();
        await AsyncTestHelpers.WaitUntilAsync(() => _server.Executed.Count == burst.Length);
        _server.CommandGate.SetResult();
        await Task.WhenAll(burst);
        _server.CommandGate = null;

        // Act & Assert
        _server.Password = "changed on the device";
        await AssertFailuresOfAnHourAsync(authentication, concurrency: 6);
    }

    [Fact]
    public async Task WhenPasswordIsRejectedWhileANonceIsIdle_ThenTheProbeFailsOnlyOnce()
    {
        // Arrange: a poll waits for its challenge while a command leaves its nonce idle.
        var authentication = CreateAuthentication();
        var commandGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var challengeGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _server.CommandGate = commandGate;
        var commandTask = SendAsync(authentication, CommandPath, isCommand: true);
        await AsyncTestHelpers.WaitUntilAsync(() => _server.Executed.Count == 1);
        _server.ChallengeDelay = _ => challengeGate.Task;
        var pollTask = AssertRefusedAsync(authentication);
        await AsyncTestHelpers.WaitUntilAsync(() => _server.IssuedNonceCount == 2);
        commandGate.SetResult();
        await commandTask;

        // Act
        _server.Password = "changed on the device";
        challengeGate.SetResult();
        await pollTask;
        var failuresBeforeProbe = _server.FailedAuthentications;
        _timeProvider.Advance(TimeSpan.FromSeconds(30));
        await AssertRefusedAsync(authentication);

        // Assert
        Assert.Equal(1, failuresBeforeProbe);
        Assert.Equal(2, _server.FailedAuthentications);
    }

    /// <summary>Sends requests every 10 seconds for an hour. HTTP may cause 7 failures in 10 minutes, the WebSocket the other 3 below the 11th.</summary>
    private async Task AssertFailuresOfAnHourAsync(ShellyAuthentication authentication, int concurrency)
    {
        var failures = new List<int>();
        for (var step = 0; step < 360; step++)
        {
            var before = _server.FailedAuthentications;
            await Task.WhenAll(Enumerable.Range(0, concurrency).Select(i => AssertRefusedAsync(authentication, (ShellyRequestKind)(i % 3))));
            failures.Add(_server.FailedAuthentications - before);
            _timeProvider.Advance(TimeSpan.FromSeconds(10));
        }

        var mostInTenMinutes = Enumerable.Range(0, failures.Count).Max(start => failures.Skip(start).Take(60).Sum());
        Assert.InRange(mostInTenMinutes, 1, 7);
    }

    [Fact]
    public async Task WhenDeviceThrottlesAReusedNonce_ThenTheNextRequestNeedsNoNewOne()
    {
        // Arrange
        var authentication = CreateAuthentication();
        await SendAsync(authentication);
        _server.ThrottleNextRequests(1);
        await AssertRefusedAsync(authentication);

        // Act
        await SendAsync(authentication, CommandPath, isCommand: true);

        // Assert
        Assert.Equal(1, _server.IssuedNonceCount);
        Assert.Equal(0, _server.FailedAuthentications);
    }

    [Fact]
    public async Task WhenEvenTheNewNonceIsStale_ThenThePasswordCountsAsNotRejectedAndCommandsAreNotBlocked()
    {
        // Arrange
        var authentication = CreateAuthentication();
        _server.ChallengeHeader = $"Digest qop=\"auth\", realm=\"{FakeShellyServer.Realm}\", nonce=\"expired\", algorithm=SHA-256, stale=true";
        var exception = await AssertRefusedAsync(authentication);

        // Act
        _server.ChallengeHeader = null;
        var status = await SendAsync(authentication, CommandPath, isCommand: true);

        // Assert
        Assert.Contains("expire", exception.Message);
        Assert.Equal(HttpStatusCode.OK, status);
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

    [Fact]
    public async Task WhenDeviceRedirectsACommandToItself_ThenTheCommandIsSentOnce()
    {
        // Arrange
        _server.RedirectLocation = "http://" + _server.HostAddress;

        // Act
        await AssertRefusedAsync(CreateAuthentication(), isCommand: true);

        // Assert
        Assert.Single(_server.CommandRequests);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // redirects a request that already carries authentication
    public async Task WhenDeviceRedirectsToAnotherHost_ThenThatHostGetsNoAuthentication(bool hasNonce)
    {
        // Arrange
        await using var otherServer = new FakeShellyServer();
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
        Assert.Empty(otherServer.Requests);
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

    [Fact]
    public async Task WhenRpcIsSentWithPassword_ThenItsDigestCoversPostToRpcAndItsBodyArrives()
    {
        // Arrange
        var authentication = CreateAuthentication();
        var bodies = new ConcurrentQueue<string>();
        _server.RpcHandler = body =>
        {
            bodies.Enqueue(body);
            return """{ "id": 1, "result": {} }"""u8.ToArray();
        };

        // Act
        var commandStatus = await SendRpcAsync(authentication);
        var pollStatus = await SendRpcAsync(authentication, ShellyRequestKind.Poll);

        // Assert
        Assert.Equal(HttpStatusCode.OK, commandStatus);
        Assert.Equal(HttpStatusCode.OK, pollStatus);
        Assert.Equal([RpcBody, RpcBody], bodies);
        Assert.Equal(0, _server.FailedAuthentications);
        Assert.Equal(1, _server.IssuedNonceCount);
        Assert.All(_server.Requests, request => Assert.True(request.IsRpc));
        Assert.All(_server.Requests, request => Assert.Equal("application/json", request.Headers["Content-Type"].Split(';')[0]));
        Assert.Equal(3, _server.Requests.Count);
        Assert.Contains("uri=\"/rpc\"", _server.Requests[1].Authorization);
        Assert.Contains("nc=00000001", _server.Requests[1].Authorization);
        Assert.Contains("nc=00000002", _server.Requests[2].Authorization);
    }

    [Fact]
    public async Task WhenThePasswordIsRejectedWhileAnRpcConnects_ThenItsBodyIsNotSent()
    {
        // Arrange: the RPC has an idle nonce and a slow connection.
        var isConnecting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var connectGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var connections = 0;
        using var handler = ShellyHttpClient.CreateHandler(hasPassword: true);
        handler.ConnectCallback = async (context, cancellationToken) =>
        {
            if (Interlocked.Increment(ref connections) == 3)
            {
                isConnecting.SetResult();
                await connectGate.Task.WaitAsync(cancellationToken);
            }

            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
            await socket.ConnectAsync(context.DnsEndPoint, cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        };
        using var client = new HttpClient(handler);
        var authentication = new ShellyAuthentication(_server.HostAddress, Password, _timeProvider, client);
        await SendAsync(authentication);

        // Act
        var rpcTask = SendRpcAsync(authentication);
        await isConnecting.Task.WaitAsync(TestTimeouts.Default);
        _server.Password = "changed on the device";
        await AssertRefusedAsync(authentication);
        connectGate.SetResult();
        var exception = await Assert.ThrowsAsync<ShellyAuthenticationException>(() => rpcTask);

        // Assert
        Assert.Contains("rejected the password", exception.Message);
        Assert.DoesNotContain(_server.Requests, request => request.IsRpc);
        Assert.Equal(1, _server.FailedAuthentications);
    }

    [Fact]
    public async Task WhenThePasswordWasRejected_ThenAnRpcIsRefusedWithoutARequest()
    {
        // Arrange
        var authentication = CreateAuthentication("wrong");
        await AssertRefusedAsync(authentication);
        var requestCount = _server.Requests.Count;

        // Act
        var commandException = await Assert.ThrowsAsync<ShellyAuthenticationException>(() => SendRpcAsync(authentication));
        var pollException = await Assert.ThrowsAsync<ShellyAuthenticationException>(() => SendRpcAsync(authentication, ShellyRequestKind.Poll));

        // Assert
        Assert.Contains("rejected the password", commandException.Message);
        Assert.Contains("rejected the password", pollException.Message);
        Assert.Equal(requestCount, _server.Requests.Count);
    }

    [Fact]
    public async Task WhenNoPasswordIsSet_ThenAnRpcIsSentWithoutAuthenticationAndAnUnauthorizedResponseIsTranslated()
    {
        // Arrange
        _server.Password = null;
        var authentication = CreateAuthentication(password: null);

        // Act
        var commandStatus = await SendRpcAsync(authentication);
        var pollStatus = await SendRpcAsync(authentication, ShellyRequestKind.Poll);
        _server.Password = Password;
        var exception = await Assert.ThrowsAsync<ShellyAuthenticationException>(() => SendRpcAsync(authentication, ShellyRequestKind.Poll));

        // Assert
        Assert.Equal(HttpStatusCode.OK, commandStatus);
        Assert.Equal(HttpStatusCode.OK, pollStatus);
        Assert.Contains("requires a password", exception.Message);
        Assert.Equal([RpcBody, RpcBody, RpcBody], _server.Requests.Select(request => request.Body));
        Assert.DoesNotContain(_server.Requests, request => request.Authorization is not null);
    }
}
