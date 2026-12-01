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

    [Fact]
    public async Task WhenAnApiTokenIsSet_ThenEveryRequestCarriesIt()
    {
        // Arrange
        var device = new FakeDevice();
        var subject = CreateSwitch(device, Token);

        // Act
        await SendEveryRequestAsync(subject, device);

        // Assert
        Assert.Equal(AllRequests, device.Requests.Select(request => request.PathAndQuery).Distinct().Order(StringComparer.Ordinal));
        Assert.All(device.Requests, request => Assert.Equal(Token, request.Token));
        Assert.All(device.Requests, request => Assert.DoesNotContain(Token, request.PathAndQuery));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task WhenNoApiTokenIsSet_ThenNoRequestCarriesOne(string? apiToken)
    {
        // Arrange
        var device = new FakeDevice();
        var subject = CreateSwitch(device, apiToken);

        // Act
        await SendEveryRequestAsync(subject, device);

        // Assert
        Assert.Equal(AllRequests, device.Requests.Select(request => request.PathAndQuery).Distinct().Order(StringComparer.Ordinal));
        Assert.All(device.Requests, request => Assert.Null(request.Token));
    }

    [Fact]
    public async Task WhenTheApiTokenHasSurroundingWhitespace_ThenItIsSentWithout()
    {
        // Arrange
        var device = new FakeDevice();
        var subject = CreateSwitch(device, $" {Token}\n");

        // Act
        await subject.TurnOnAsync(CancellationToken.None);

        // Assert
        Assert.All(device.Requests, request => Assert.Equal(Token, request.Token));
    }

    [Fact]
    public async Task WhenTheApiTokenChangesWhilePolling_ThenTheNextPollsUseIt()
    {
        // Arrange
        var device = new FakeDevice();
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
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task WhenTheSwitchRejectsTheApiToken_ThenTheStatusSaysSoWithoutTheToken(HttpStatusCode rejection)
    {
        // Arrange
        var device = new FakeDevice { RequiredToken = Token, Rejection = rejection };
        var logger = new RecordingLogger();
        var subject = CreateSwitch(device, "wrong-token", logger);
        subject.RetryInterval = TimeSpan.FromHours(1);

        // Act
        await subject.StartAsync(CancellationToken.None);
        try
        {
            // Assert - the message is set after the status.
            await AsyncTestHelpers.WaitUntilAsync(() =>
                subject.Status == ServiceStatus.Error && subject.StatusMessage != "Connecting...");
            Assert.Equal(
                $"The switch denied access ({(int)rejection} {rejection}). Check that the API token matches the one set on the switch.",
                subject.StatusMessage);
            Assert.False(subject.IsConnected);
            Assert.Single(logger.Entries);
            Assert.All(logger.Entries, entry => Assert.DoesNotContain("wrong-token", entry));
        }
        finally
        {
            await subject.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task WhenTheSwitchRequiresAnApiTokenAndNoneIsSet_ThenTheStatusAsksForOne()
    {
        // Arrange
        var device = new FakeDevice { RequiredToken = Token };
        var subject = CreateSwitch(device, apiToken: null);
        subject.RetryInterval = TimeSpan.FromHours(1);

        // Act
        await subject.StartAsync(CancellationToken.None);
        try
        {
            // Assert - the message is set after the status.
            await AsyncTestHelpers.WaitUntilAsync(() =>
                subject.Status == ServiceStatus.Error && subject.StatusMessage != "Connecting...");
            Assert.Equal(
                "The switch denied access (401 Unauthorized). Enter the API token that is set on the switch.",
                subject.StatusMessage);
        }
        finally
        {
            await subject.StopAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.BadRequest)]
    public async Task WhenOnlyThePollIsRejected_ThenTheSwitchWaitsForTheRetryInterval(HttpStatusCode rejection)
    {
        // Arrange - /info answers without a token, so reconnecting succeeds and only the poll fails.
        var device = new FakeDevice { RequiredToken = Token, Rejection = rejection, IsInformationPublic = true };
        var subject = CreateSwitch(device, "wrong-token");
        subject.RetryInterval = TimeSpan.FromHours(1);
        var reconnected = device.WaitForInformationRequestAsync(number: 2);

        // Act
        await subject.StartAsync(CancellationToken.None);
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(() => device.Requests.Any(request => request.PathAndQuery == "/report"));

            // Assert
            await Assert.ThrowsAsync<TimeoutException>(() => reconnected.WaitAsync(TimeSpan.FromMilliseconds(200)));
            Assert.Equal(ServiceStatus.Error, subject.Status);
            Assert.False(subject.IsConnected);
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
    public async Task WhenARequestIsSent_ThenItDoesNotAcceptAnEncoding()
    {
        // Arrange
        await using var server = new LoopbackServer("HTTP/1.1 500 Internal Server Error");
        var subject = new MyStromSwitch(NullLogger<MyStromSwitch>.Instance) { HostAddress = server.HostAddress };

        // Act
        await Assert.ThrowsAsync<HttpRequestException>(() => subject.TurnOnAsync(CancellationToken.None));

        // Assert - the CORS protection of the switch rejects such requests.
        Assert.DoesNotContain("Accept-Encoding", Assert.Single(server.Requests), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WhenTheHandlerIsCreated_ThenItUsesNoRedirectsAndNoProxyAndLimitsTheConnectTime()
    {
        // Act
        using var handler = MyStromHttpClient.CreateHandler();

        // Assert
        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseProxy);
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

    private sealed record RecordedRequest(string PathAndQuery, string? Token);

    /// <summary>
    /// Records the requests and answers them, with <see cref="Rejection"/> when they lack the required token.
    /// </summary>
    private sealed class FakeDevice : HttpMessageHandler
    {
        private readonly ConcurrentQueue<RecordedRequest> _requests = new();
        private readonly TaskCompletionSource _informationRequested = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _expectedInformationRequests = int.MaxValue;
        private int _informationRequestCount;

        public string? RequiredToken { get; init; }

        public HttpStatusCode Rejection { get; init; } = HttpStatusCode.Unauthorized;

        public bool IsInformationPublic { get; init; }

        public RecordedRequest[] Requests => _requests.ToArray();

        /// <summary>Returns a task that completes with the given request to /info. Call it before the first request.</summary>
        public Task WaitForInformationRequestAsync(int number)
        {
            _expectedInformationRequests = number;
            return _informationRequested.Task;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            // Without this a retry loop without a pause would never yield to the test.
            await Task.Yield();

            var path = request.RequestUri!.AbsolutePath;
            var token = request.Headers.TryGetValues("Token", out var values) ? Assert.Single(values) : null;
            _requests.Enqueue(new RecordedRequest(request.RequestUri.PathAndQuery, token));
            if (path == "/info" && Interlocked.Increment(ref _informationRequestCount) == _expectedInformationRequests)
            {
                _informationRequested.SetResult();
            }

            if (RequiredToken is not null && token != RequiredToken && !(IsInformationPublic && path == "/info"))
            {
                return new HttpResponseMessage(Rejection);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    path switch
                    {
                        "/info" => """{"version":"4.0.14"}""",
                        "/report" => """{"power":0,"relay":true,"energy_since_boot":0,"time_since_boot":100}""",
                        "/api/v1/temperature" => """{"measured":20,"compensation":0,"compensated":20}""",
                        _ => ""
                    },
                    Encoding.UTF8,
                    "application/json")
            };
        }
    }

    private sealed class RecordingLogger : ILogger<MyStromSwitch>
    {
        private readonly ConcurrentQueue<string> _entries = new();

        public string[] Entries => _entries.ToArray();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            _entries.Enqueue(formatter(state, exception) + Environment.NewLine + exception);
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
                catch (Exception exception) when (exception is SocketException or ObjectDisposedException)
                {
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
