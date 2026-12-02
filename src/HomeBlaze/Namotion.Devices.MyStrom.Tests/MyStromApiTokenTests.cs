using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.Services;
using HomeBlaze.Services.Secrets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Xunit;

namespace Namotion.Devices.MyStrom.Tests;

public class MyStromApiTokenTests
{
    private const string Token = "test-token-1";

    private static readonly string[] AllRequests =
        ["/api/v1/temperature", "/info", "/relay?state=0", "/relay?state=1", "/report"];

    [Theory]
    [InlineData(Token, Token)]
    [InlineData($" {Token}\n", Token)]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData(" ", null)]
    public async Task WhenRequestsAreSent_ThenEachCarriesTheTrimmedApiTokenOrNone(string? apiToken, string? expectedToken)
    {
        // Arrange
        var device = new FakeDevice { RequiresToken = expectedToken is not null };
        var subject = CreateSwitch(device, apiToken);

        // Act
        await SendEveryRequestAsync(subject, device);

        // Assert - the exact paths and queries also show that no URL contains the token. With a token, the connection
        // also checks with one /report without it that the switch requires it.
        Assert.Equal(AllRequests, device.Requests.Select(request => request.PathAndQuery).Distinct().Order(StringComparer.Ordinal));
        var requestsWithoutToken = device.Requests.Where(request => request.Token != expectedToken).ToArray();
        if (expectedToken is null)
        {
            Assert.Empty(requestsWithoutToken);
        }
        else
        {
            Assert.Equal([new RecordedRequest("/report", null)], requestsWithoutToken);
        }
    }

    [Fact]
    public async Task WhenTheApiTokenChangesWhilePolling_ThenTheNextPollsUseIt()
    {
        // Arrange
        var device = new FakeDevice { RequiresToken = true };
        var subject = CreateSwitch(device, Token);
        subject.PollingInterval = TimeSpan.FromHours(1);

        await subject.StartAsync(CancellationToken.None);
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(() => subject.LastUpdated is not null);

            // Act
            subject.ApiToken = "test-token-2";
            await subject.ApplyConfigurationAsync(CancellationToken.None);

            // Assert
            await AsyncTestHelpers.WaitUntilAsync(() =>
                device.Requests.Any(request => request is { PathAndQuery: "/api/v1/temperature", Token: "test-token-2" }));
        }
        finally
        {
            await subject.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task WhenTheApiTokenIsCorrectedWhileWaitingForTheRetry_ThenTheSwitchReconnectsAtOnce()
    {
        // Arrange
        var device = new FakeDevice { RequiredToken = Token };
        var subject = CreateSwitch(device, "wrong-token");
        subject.RetryInterval = TimeSpan.FromHours(1);

        await subject.StartAsync(CancellationToken.None);
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(() => subject.Status == ServiceStatus.Error);

            // Act
            subject.ApiToken = Token;
            await subject.ApplyConfigurationAsync(CancellationToken.None);

            // Assert
            await AsyncTestHelpers.WaitUntilAsync(() => subject is { Status: ServiceStatus.Running, IsConnected: true, LastUpdated: not null });
            Assert.Null(subject.StatusMessage);
        }
        finally
        {
            await subject.StopAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData("wrong-token", HttpStatusCode.Unauthorized, "The switch denied access (401 Unauthorized). Check that the API token matches the one set on the switch.")]
    [InlineData("wrong-token", HttpStatusCode.Forbidden, "The switch denied access (403 Forbidden). Check that the API token matches the one set on the switch.")]
    [InlineData(null, HttpStatusCode.Unauthorized, "The switch denied access (401 Unauthorized). Enter the API token that is set on the switch.")]
    [InlineData("wrong-token", HttpStatusCode.InternalServerError, "The switch rejected the request (500 InternalServerError).")]
    public async Task WhenTheSwitchRejectsTheConnection_ThenTheStatusSaysWhyWithoutTheToken(
        string? apiToken, HttpStatusCode rejection, string expectedMessage)
    {
        // Arrange
        var device = new FakeDevice { RequiredToken = Token, Rejection = rejection };
        var logger = new RecordingLogger<MyStromSwitch>();
        var subject = CreateSwitch(device, apiToken, logger);
        subject.RetryInterval = TimeSpan.FromHours(1);

        // Act
        await subject.StartAsync(CancellationToken.None);
        try
        {
            // Assert
            await AsyncTestHelpers.WaitUntilAsync(() => subject.StatusMessage == expectedMessage, () => subject.StatusMessage);
            Assert.Equal(ServiceStatus.Error, subject.Status);
            Assert.False(subject.IsConnected);
            var entry = Assert.Single(logger.Entries);
            Assert.DoesNotContain("wrong-token", $"{entry.Message}{entry.Exception}");
        }
        finally
        {
            await subject.StopAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData(Token)]
    [InlineData($" {Token}\n")]
    public async Task WhenAnApiTokenIsSetButTheSwitchDoesNotRequireOne_ThenTheSwitchIsInErrorAndDoesNotPoll(string apiToken)
    {
        // Arrange
        var device = new FakeDevice();
        var subject = CreateSwitch(device, apiToken);
        subject.RetryInterval = TimeSpan.FromHours(1);

        // Act
        await subject.StartAsync(CancellationToken.None);
        try
        {
            // Assert
            await AsyncTestHelpers.WaitUntilAsync(
                () => subject.StatusMessage == "An API token is set, but the switch does not require one. Set it on the switch, or remove it here.",
                () => subject.StatusMessage);
            Assert.Equal(ServiceStatus.Error, subject.Status);
            Assert.False(subject.IsConnected);
            Assert.Null(subject.IsOn);
            Assert.Equal(0, device.CountRequests("/api/v1/temperature"));
            Assert.DoesNotContain(device.Requests, request => request is { PathAndQuery: "/report", Token: not null });
        }
        finally
        {
            await subject.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task WhenTheSwitchDoesNotRequireTheApiToken_ThenItsInformationIsReadAndAnOperationDoesNotConnectIt()
    {
        // Arrange
        var device = new FakeDevice();
        var subject = CreateSwitch(device, Token);
        subject.RetryInterval = TimeSpan.FromHours(1);
        await subject.StartAsync(CancellationToken.None);
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(() => subject.StatusMessage?.StartsWith("An API token is set") == true);

            // Act
            await subject.TurnOnAsync(CancellationToken.None);

            // Assert - the information identifies the switch, and the error state stays.
            Assert.Equal("4.0.14", subject.FirmwareVersion);
            Assert.False(subject.IsConnected);
            Assert.False(subject.TurnOff_IsEnabled);
            Assert.Equal(ServiceStatus.Error, subject.Status);
        }
        finally
        {
            await subject.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task WhenTheReportWithoutTheApiTokenClosesTheConnection_ThenTheSwitchIsInErrorAndDoesNotPoll()
    {
        // Arrange
        var device = new FakeDevice { GetPollFailure = _ => PollFailure.ConnectionClosed, FailsOnlyWithoutToken = true };
        var subject = CreateSwitch(device, Token);
        subject.RetryInterval = TimeSpan.FromHours(1);

        // Act
        await subject.StartAsync(CancellationToken.None);
        try
        {
            // Assert
            await AsyncTestHelpers.WaitUntilAsync(() => subject.StatusMessage == "The connection was closed.", () => subject.StatusMessage);
            Assert.Equal(ServiceStatus.Error, subject.Status);
            Assert.False(subject.IsConnected);
            Assert.Equal(0, device.CountRequests("/api/v1/temperature"));
        }
        finally
        {
            await subject.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task WhenTheReportWithoutTheApiTokenIsNotAnswered_ThenTheConnectTimeoutApplies()
    {
        // Arrange
        var device = new FakeDevice { HangsWithoutToken = true };
        var subject = new MyStromSwitch(() => new HttpClient(device, disposeHandler: false), NullLogger<MyStromSwitch>.Instance)
        {
            HostAddress = "switch.test",
            ApiToken = Token,
            RetryInterval = TimeSpan.FromHours(1),
            PollRequestTimeout = TimeSpan.FromMilliseconds(500)
        };

        // Act
        await subject.StartAsync(CancellationToken.None);
        try
        {
            // Assert
            await AsyncTestHelpers.WaitUntilAsync(
                () => subject.StatusMessage == "The device did not answer within 0.5 seconds.", () => subject.StatusMessage);
            Assert.False(subject.IsConnected);
        }
        finally
        {
            await subject.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task WhenTheSwitchStartsRequiringTheApiToken_ThenTheSwitchConnectsAfterTheSettingsAreSaved()
    {
        // Arrange
        var device = new FakeDevice();
        var subject = CreateSwitch(device, Token);
        subject.RetryInterval = TimeSpan.FromHours(1);
        await subject.StartAsync(CancellationToken.None);
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(() => subject.Status == ServiceStatus.Error && subject.StatusMessage != "Connecting...");

            // Act
            device.RequiresToken = true;
            await subject.ApplyConfigurationAsync(CancellationToken.None);

            // Assert
            await AsyncTestHelpers.WaitUntilAsync(() => subject is { Status: ServiceStatus.Running, IsConnected: true, LastUpdated: not null });
            Assert.Null(subject.StatusMessage);
        }
        finally
        {
            await subject.StopAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData(PollFailure.Unauthorized)]
    [InlineData(PollFailure.ServerError)]
    [InlineData(PollFailure.Text)]
    [InlineData(PollFailure.ErrorObject)]
    [InlineData(PollFailure.Null)]
    public async Task WhenTheReportWithoutTheApiTokenFails_ThenTheSwitchConnects(PollFailure failure)
    {
        // Arrange - the request without the token fails; the polls with it succeed.
        var device = new FakeDevice { GetPollFailure = _ => failure, FailsOnlyWithoutToken = true };
        var subject = CreateSwitch(device, Token);
        subject.PollingInterval = TimeSpan.FromHours(1);

        // Act
        await subject.StartAsync(CancellationToken.None);
        try
        {
            // Assert
            await AsyncTestHelpers.WaitUntilAsync(() => subject is { Status: ServiceStatus.Running, IsConnected: true, LastUpdated: not null });
            Assert.Null(subject.StatusMessage);
        }
        finally
        {
            await subject.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task WhenNoApiTokenIsSet_ThenNoRequestChecksWhetherOneIsRequired()
    {
        // Arrange
        var device = new FakeDevice();
        var subject = CreateSwitch(device, apiToken: null);
        subject.PollingInterval = TimeSpan.FromHours(1);

        // Act
        await subject.StartAsync(CancellationToken.None);
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(() => subject.LastUpdated is not null);

            // Assert
            Assert.Equal(1, device.CountRequests("/report"));
            Assert.Equal(ServiceStatus.Running, subject.Status);
        }
        finally
        {
            await subject.StopAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData("/report", PollFailure.Unauthorized)]
    [InlineData("/report", PollFailure.ServerError)]
    [InlineData("/report", PollFailure.ConnectionClosed)]
    [InlineData("/report", PollFailure.Text)]
    [InlineData("/report", PollFailure.ErrorObject)]
    [InlineData("/report", PollFailure.Null)]
    [InlineData("/api/v1/temperature", PollFailure.ServerError)]
    public async Task WhenTheFirstPollFails_ThenTheSwitchWaitsForTheRetryInterval(string failingPath, PollFailure failure)
    {
        // Arrange - /info answers, so reconnecting at once would succeed and fail again without a pause.
        var device = new FakeDevice { RequiresToken = true, FailingPath = failingPath, GetPollFailure = _ => failure };
        var subject = CreateSwitch(device, Token);
        subject.RetryInterval = TimeSpan.FromHours(1);

        // Act
        await subject.StartAsync(CancellationToken.None);
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(() => subject.Status == ServiceStatus.Error);

            // Assert
            await Assert.ThrowsAsync<TimeoutException>(() => AsyncTestHelpers.WaitUntilAsync(
                () => device.CountRequests("/info") > 1, timeout: TimeSpan.FromMilliseconds(200)));
            Assert.Equal(ServiceStatus.Error, subject.Status);
            Assert.False(subject.IsConnected);
            Assert.Null(subject.IsOn);
        }
        finally
        {
            await subject.StopAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData(PollFailure.Text)]
    [InlineData(PollFailure.ErrorObject)]
    [InlineData(PollFailure.Null)]
    public async Task WhenTheReportIsUnexpected_ThenTheStatusSaysSo(PollFailure failure)
    {
        // Arrange
        var device = new FakeDevice { RequiresToken = true, GetPollFailure = _ => failure };
        var subject = CreateSwitch(device, Token);
        subject.RetryInterval = TimeSpan.FromHours(1);

        // Act
        await subject.StartAsync(CancellationToken.None);
        try
        {
            // Assert
            await AsyncTestHelpers.WaitUntilAsync(
                () => subject.StatusMessage == "The switch sent an unexpected answer. Check the IP address and the API token.",
                () => subject.StatusMessage);
        }
        finally
        {
            await subject.StopAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData(PollFailure.Text)]
    [InlineData(PollFailure.ErrorObject)]
    [InlineData(PollFailure.Null)]
    public async Task WhenTheReportAfterAnOperationIsUnexpected_ThenTheOperationThrows(PollFailure failure)
    {
        // Arrange
        var device = new FakeDevice { GetPollFailure = _ => failure };
        var subject = CreateSwitch(device, Token);

        // Act & Assert
        await Assert.ThrowsAsync<JsonException>(() => subject.TurnOffAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData(PollFailure.ServerError)]
    [InlineData(PollFailure.ConnectionClosed)]
    public async Task WhenAPollFailsAfterASuccessfulOne_ThenTheSwitchReconnectsAtOnce(PollFailure failure)
    {
        // Arrange
        var device = new FakeDevice { RequiresToken = true, GetPollFailure = number => number == 2 ? failure : null };
        var subject = CreateSwitch(device, Token);
        subject.PollingInterval = TimeSpan.FromMilliseconds(1);
        subject.RetryInterval = TimeSpan.FromHours(1);

        // Act
        await subject.StartAsync(CancellationToken.None);
        try
        {
            // Assert
            await AsyncTestHelpers.WaitUntilAsync(() =>
                device.CountRequests("/report") >= 3 && subject is { Status: ServiceStatus.Running, IsConnected: true });
            Assert.Equal(2, device.CountRequests("/info"));
        }
        finally
        {
            await subject.StopAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData(true, HttpStatusCode.Unauthorized)]
    [InlineData(false, HttpStatusCode.Unauthorized)]
    [InlineData(true, HttpStatusCode.InternalServerError)]
    [InlineData(false, HttpStatusCode.InternalServerError)]
    public async Task WhenTheSwitchRejectsAnOperation_ThenItThrowsWithoutTheTokenAndReadsNoReport(bool isTurnOn, HttpStatusCode rejection)
    {
        // Arrange
        var device = new FakeDevice { RequiredToken = Token, Rejection = rejection };
        var subject = CreateSwitch(device, "wrong-token");
        subject.IsOn = !isTurnOn;

        // Act
        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => isTurnOn
            ? subject.TurnOnAsync(CancellationToken.None)
            : subject.TurnOffAsync(CancellationToken.None));

        // Assert
        Assert.Equal(rejection, exception.StatusCode);
        Assert.DoesNotContain("wrong-token", exception.ToString());
        Assert.Equal(isTurnOn ? "/relay?state=1" : "/relay?state=0", Assert.Single(device.Requests).PathAndQuery);
        Assert.Equal(!isTurnOn, subject.IsOn);
    }

    [Fact]
    public async Task WhenTurnOffIsNotAllowed_ThenNoRequestIsSent()
    {
        // Arrange
        var device = new FakeDevice();
        var subject = CreateSwitch(device, Token);
        subject.AllowTurnOff = false;

        // Act
        await subject.TurnOffAsync(CancellationToken.None);

        // Assert
        Assert.Empty(device.Requests);
    }

    [Theory]
    [InlineData("wrong\r\nX-Other: token")]
    [InlineData("wrongétoken")]
    public async Task WhenTheApiTokenCannotBeSent_ThenTheExceptionDoesNotShowIt(string apiToken)
    {
        // Arrange - the client of the switch, as the handler checks some of the characters.
        await using var server = new LoopbackServer("HTTP/1.1 200 OK");
        var subject = new MyStromSwitch(NullLogger<MyStromSwitch>.Instance)
        {
            HostAddress = server.HostAddress,
            ApiToken = apiToken
        };

        // Act
        var exception = await Assert.ThrowsAnyAsync<Exception>(() => subject.TurnOnAsync(CancellationToken.None));

        // Assert
        Assert.DoesNotContain("wrong", exception.ToString());
        Assert.DoesNotContain(server.Requests, request => request.Contains("wrong"));
    }

    [Fact]
    public async Task WhenTheSwitchAnswersWithARedirect_ThenTheTokenIsNotSentToItsTarget()
    {
        // Arrange - the client of the switch, which redirects to another host and port.
        await using var target = new LoopbackServer("HTTP/1.1 200 OK");
        await using var server = new LoopbackServer($"HTTP/1.1 302 Found\r\nLocation: http://{target.HostAddress}/relay?state=1");
        var subject = new MyStromSwitch(NullLogger<MyStromSwitch>.Instance)
        {
            HostAddress = server.HostAddress,
            ApiToken = Token
        };

        // Act
        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => subject.TurnOnAsync(CancellationToken.None));

        // Assert
        Assert.Equal(HttpStatusCode.Found, exception.StatusCode);
        Assert.Contains($"Token: {Token}\r\n", Assert.Single(server.Requests));
        Assert.Empty(target.Requests);
    }

    [Fact]
    public void WhenTheHandlerIsCreated_ThenItUsesNoProxyOrDecompressionAndLimitsTheConnectTime()
    {
        // Act
        using var handler = MyStromHttpClient.CreateHandler();

        // Assert
        Assert.False(handler.UseProxy);
        Assert.Equal(DecompressionMethods.None, handler.AutomaticDecompression);
        Assert.Equal(TimeSpan.FromSeconds(10), handler.ConnectTimeout);
    }

    [Fact]
    public void WhenTheSwitchIsSerialized_ThenTheTokenIsStoredAsASecretAndReadBack()
    {
        // Arrange
        var directory = Directory.CreateTempSubdirectory("mystrom-secrets-");
        try
        {
            var typeProvider = new TypeProvider();
            typeProvider.AddTypes([typeof(MyStromSwitch)]);
            var store = new SecretStore(Path.Combine(directory.FullName, "Secrets.json"));
            var services = new ServiceCollection();
            services.AddSingleton(store);
            services.AddSingleton(InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry());
            services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
            using var serviceProvider = services.BuildServiceProvider();
            var serializer = new ConfigurableSubjectSerializer(typeProvider, serviceProvider);
            var subject = Assert.IsType<MyStromSwitch>(serializer.Deserialize($$"""{"$type":"{{typeof(MyStromSwitch).FullName}}"}"""));
            Assert.Null(subject.ApiToken);
            subject.ApiToken = Token;

            // Act
            var json = serializer.Serialize(subject);

            // Assert
            Assert.DoesNotContain(Token, json);
            using var document = JsonDocument.Parse(json);
            var reference = document.RootElement.GetProperty("apiToken").GetString()!;
            Assert.StartsWith("$secret:", reference);
            Assert.True(store.TryGet(reference["$secret:".Length..], out var stored));
            Assert.Equal(Token, stored);
            Assert.Equal(Token, Assert.IsType<MyStromSwitch>(serializer.Deserialize(json)).ApiToken);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static MyStromSwitch CreateSwitch(FakeDevice device, string? apiToken, ILogger<MyStromSwitch>? logger = null) =>
        new(() => new HttpClient(device, disposeHandler: false), logger ?? NullLogger<MyStromSwitch>.Instance)
        {
            HostAddress = "switch.test",
            ApiToken = apiToken
        };

    private static async Task SendEveryRequestAsync(MyStromSwitch subject, FakeDevice device)
    {
        await subject.TurnOnAsync(CancellationToken.None);
        await subject.TurnOffAsync(CancellationToken.None);
        await subject.StartAsync(CancellationToken.None);
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(() =>
                device.Requests.Any(request => request.PathAndQuery == "/api/v1/temperature"));
        }
        finally
        {
            await subject.StopAsync(CancellationToken.None);
        }
    }

    public enum PollFailure
    {
        Unauthorized,
        ServerError,
        ConnectionClosed,
        Text,
        ErrorObject,
        Null
    }

    private sealed record RecordedRequest(string PathAndQuery, string? Token);

    /// <summary>
    /// Records the requests and answers them, with <see cref="Rejection"/> when they lack the required token.
    /// </summary>
    private sealed class FakeDevice : HttpMessageHandler
    {
        private readonly ConcurrentQueue<RecordedRequest> _requests = new();
        private int _failingPathRequestCount;

        public string? RequiredToken { get; init; }

        /// <summary>Gets or sets whether a request without a token is rejected, whichever token it has otherwise.</summary>
        public bool RequiresToken { get; set; }

        /// <summary>Gets whether only requests without a token fail as <see cref="GetPollFailure"/> says.</summary>
        public bool FailsOnlyWithoutToken { get; init; }

        /// <summary>Gets whether a request without a token is never answered.</summary>
        public bool HangsWithoutToken { get; init; }

        public HttpStatusCode Rejection { get; init; } = HttpStatusCode.Unauthorized;

        public string FailingPath { get; init; } = "/report";

        /// <summary>Gets how the request to <see cref="FailingPath"/> with the given number, starting at 1, fails, or null when it succeeds.</summary>
        public Func<int, PollFailure?> GetPollFailure { get; init; } = _ => null;

        public RecordedRequest[] Requests => _requests.ToArray();

        public int CountRequests(string pathAndQuery) => _requests.Count(request => request.PathAndQuery == pathAndQuery);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            // Without this a retry loop without a pause would never yield to the test.
            await Task.Yield();

            var path = request.RequestUri!.AbsolutePath;
            var token = request.Headers.TryGetValues("Token", out var values) ? Assert.Single(values) : null;
            _requests.Enqueue(new RecordedRequest(request.RequestUri.PathAndQuery, token));
            if (HangsWithoutToken && token is null)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            if ((RequiredToken is not null && token != RequiredToken) || (RequiresToken && token is null))
            {
                return new HttpResponseMessage(Rejection);
            }

            if (path == FailingPath && (!FailsOnlyWithoutToken || token is null) && GetPollFailure(Interlocked.Increment(ref _failingPathRequestCount)) is { } failure)
            {
                return failure switch
                {
                    PollFailure.Unauthorized => new HttpResponseMessage(HttpStatusCode.Unauthorized),
                    PollFailure.ServerError => new HttpResponseMessage(HttpStatusCode.InternalServerError),
                    PollFailure.Text => CreateAnswer("Access denied"),
                    PollFailure.ErrorObject => CreateAnswer("""{"error":"Access denied"}"""),
                    PollFailure.Null => CreateAnswer("null"),
                    _ => throw new HttpRequestException("The connection was closed.")
                };
            }

            return CreateAnswer(path switch
            {
                "/info" => """{"version":"4.0.14"}""",
                "/report" => """{"power":0,"relay":true,"energy_since_boot":0,"time_since_boot":100}""",
                "/api/v1/temperature" => """{"measured":20,"compensation":0,"compensated":20}""",
                _ => ""
            });
        }

        private static HttpResponseMessage CreateAnswer(string content) =>
            new(HttpStatusCode.OK) { Content = new StringContent(content, Encoding.UTF8, "application/json") };
    }

    /// <summary>
    /// A server on 127.0.0.1 that records the head of each request and answers it with the given status line and headers.
    /// </summary>
    private sealed class LoopbackServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly ConcurrentQueue<string> _requests = new();
        private readonly string _responseHead;
        private readonly Task _loop;

        public LoopbackServer(string responseHead)
        {
            _responseHead = responseHead;
            _listener.Start();
            HostAddress = _listener.LocalEndpoint.ToString()!;
            _loop = RunAsync();
        }

        public string HostAddress { get; }

        public string[] Requests => _requests.ToArray();

        private async Task RunAsync()
        {
            while (true)
            {
                try
                {
                    using var client = await _listener.AcceptTcpClientAsync();
                    await AnswerAsync(client);
                }
                catch (IOException)
                {
                    // The client closed the connection.
                }
                catch (Exception exception) when (exception is SocketException or InvalidOperationException)
                {
                    // The listener was stopped, possibly before the accept started.
                    return;
                }
            }
        }

        private async Task AnswerAsync(TcpClient client)
        {
            var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.Latin1, leaveOpen: true);
            var request = new StringBuilder();
            while (await reader.ReadLineAsync() is { } line)
            {
                if (line.Length > 0)
                {
                    request.Append(line).Append("\r\n");
                    continue;
                }

                _requests.Enqueue(request.ToString());
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"{_responseHead}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));
                return;
            }
        }

        public async ValueTask DisposeAsync()
        {
            _listener.Stop();
            await _loop;
        }
    }
}
