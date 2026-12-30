using System.IO.Pipelines;
using System.Net;
using HueApi;
using HueApi.BridgeLocator;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.Philips.Hue.Tests.Testing;
using Namotion.Interceptor.Testing;
using Xunit;

namespace Namotion.Devices.Philips.Hue.Tests;

public class HueBridgeHostAddressTests
{
    private const string BridgeId = "001788fffe1a2b3c";
    private const string OtherBridgeId = "001788fffe999999";
    private const string HostAddress = "192.0.2.10";
    private const string DiscoveredAddress = "192.0.2.99";
    private const string AppKey = "secret-app-key";

    private readonly RecordingLogger<HueBridge> _logger = new();
    private readonly FakeTimeProvider _timeProvider = new();
    private readonly FakeLocator _locator = new();
    private int _locatorCreations;

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task WhenNoHostAddressIsConfigured_ThenTheLocatorsRunWithoutARequest(string? hostAddress)
    {
        // Arrange
        var handler = new FakeHandler(_ => AnswerBridgeId(BridgeId));
        using var bridge = CreateBridge(handler, hostAddress);

        // Act
        var located = await bridge.DiscoverBridgeAsync(CancellationToken.None);

        // Assert
        Assert.Equal(DiscoveredAddress, located?.IpAddress);
        Assert.Equal(1, _locator.Calls);
        Assert.Empty(handler.Requests);
        Assert.Empty(_logger.Entries);
    }

    [Theory]
    [InlineData("192.0.2.10", "001788fffe1a2b3c", "192.0.2.10")]
    [InlineData("192.0.2.10", "001788FFFE1A2B3C", "192.0.2.10")]
    [InlineData(" hue.example.com:8443 ", "001788FffE1a2B3c", "hue.example.com:8443")]
    public async Task WhenTheConfiguredBridgeIsAtTheHostAddress_ThenItIsUsedWithoutCreatingLocators(
        string hostAddress, string reportedBridgeId, string expectedAddress)
    {
        // Arrange
        var handler = new FakeHandler(_ => AnswerBridgeId(reportedBridgeId));
        using var bridge = CreateBridge(handler, hostAddress);

        // Act
        var located = await bridge.DiscoverBridgeAsync(CancellationToken.None);

        // Assert
        Assert.Equal(expectedAddress, located?.IpAddress);
        Assert.Equal(0, _locatorCreations);
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task WhenTheBridgeIsSearchedTwice_ThenEachSearchUsesItsOwnLocators()
    {
        // Arrange
        var locators = new List<FakeLocator>();
        using var bridge = new HueBridge(
            _logger,
            () => throw new InvalidOperationException("No host address is configured."),
            () =>
            {
                var locator = new FakeLocator();
                locators.Add(locator);
                return [locator];
            },
            _timeProvider)
        {
            BridgeId = BridgeId
        };

        // Act
        await bridge.DiscoverBridgeAsync(CancellationToken.None);
        await bridge.DiscoverBridgeAsync(CancellationToken.None);

        // Assert
        Assert.Equal([1, 1], locators.Select(locator => locator.Calls));
    }

    [Fact]
    public async Task WhenTheBridgeIdIsRequested_ThenTheRequestDoesNotContainTheAppKey()
    {
        // Arrange
        var handler = new FakeHandler(_ => AnswerBridgeId(BridgeId));
        using var bridge = CreateBridge(handler);

        // Act
        await bridge.DiscoverBridgeAsync(CancellationToken.None);

        // Assert
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal(new Uri("https://192.0.2.10/api/config"), request.RequestUri);
        Assert.Null(request.Content);
        Assert.DoesNotContain(AppKey, request.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenAnotherBridgeIsAtTheHostAddress_ThenItIsNotUsedAndTheLocatorsRun()
    {
        // Arrange
        var handler = new FakeHandler(_ => AnswerBridgeId(OtherBridgeId));
        using var bridge = CreateBridge(handler);

        // Act & Assert
        await AssertLocatorsRunAfterOneWarningAsync(bridge);
        Assert.Contains(OtherBridgeId, Assert.Single(_logger.Warnings), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html></html>")]
    [InlineData("null")]
    [InlineData("""[{"error":{"type":1}}]""")]
    [InlineData("{}")]
    [InlineData("""{"bridgeid":null}""")]
    [InlineData("""{"bridgeid":""}""")]
    [InlineData("""{"bridgeid":5}""")]
    public async Task WhenTheHostAddressAnswersWithInvalidContent_ThenTheLocatorsRun(string content)
    {
        // Arrange
        var handler = new FakeHandler(_ => Answer(content));
        using var bridge = CreateBridge(handler);

        // Act & Assert
        await AssertLocatorsRunAfterOneWarningAsync(bridge);
    }

    [Fact]
    public async Task WhenTheHostAddressAnswersWithTooMuchContent_ThenTheLocatorsRun()
    {
        // Arrange
        var content = $$"""{"bridgeid":"{{BridgeId}}","name":"{{new string('x', HueBridgeIdentity.MaximumResponseBytes)}}"}""";
        var handler = new FakeHandler(_ => Answer(content));
        using var bridge = CreateBridge(handler);

        // Act & Assert
        await AssertLocatorsRunAfterOneWarningAsync(bridge);
    }

    [Fact]
    public async Task WhenTheHostAddressAnswersWithAnErrorStatus_ThenTheLocatorsRun()
    {
        // Arrange
        var handler = new FakeHandler(_ => AnswerBridgeId(BridgeId, HttpStatusCode.InternalServerError));
        using var bridge = CreateBridge(handler);

        // Act & Assert
        await AssertLocatorsRunAfterOneWarningAsync(bridge);
    }

    [Fact]
    public async Task WhenTheHostAddressIsUnreachable_ThenTheLocatorsRun()
    {
        // Arrange
        var handler = new FakeHandler(_ => throw new HttpRequestException("Connection refused"));
        using var bridge = CreateBridge(handler);

        // Act & Assert
        await AssertLocatorsRunAfterOneWarningAsync(bridge);
    }

    [Theory]
    [InlineData("https://192.0.2.10")]
    [InlineData("192.0.2.10/path")]
    [InlineData("user@192.0.2.10")]
    public async Task WhenTheHostAddressIsInvalid_ThenTheLocatorsRunWithoutARequest(string hostAddress)
    {
        // Arrange
        var handler = new FakeHandler(_ => AnswerBridgeId(BridgeId));
        using var bridge = CreateBridge(handler, hostAddress);

        // Act & Assert
        await AssertLocatorsRunAfterOneWarningAsync(bridge);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTheHostAddressDoesNotAnswerWithinFiveSeconds_ThenTheLocatorsRun(bool answersHeaders)
    {
        // Arrange
        var handler = new FakeHandler(cancellationToken => Hang(answersHeaders, cancellationToken));
        using var bridge = CreateBridge(handler);

        // Act
        var discovery = bridge.DiscoverBridgeAsync(CancellationToken.None);
        var requestCancellation = await handler.Started.WaitAsync(TestTimeouts.Default);
        _timeProvider.Advance(TimeSpan.FromSeconds(4.9));
        var isCanceledEarly = requestCancellation.IsCancellationRequested;
        _timeProvider.Advance(TimeSpan.FromSeconds(0.2));
        var located = await discovery.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(isCanceledEarly);
        Assert.Equal(DiscoveredAddress, located?.IpAddress);
        Assert.Contains(HostAddress, Assert.Single(_logger.Warnings), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTheDiscoveryIsCanceledDuringTheRequest_ThenTheCancellationPropagates(bool answersHeaders)
    {
        // Arrange
        var handler = new FakeHandler(cancellationToken => Hang(answersHeaders, cancellationToken));
        using var bridge = CreateBridge(handler);
        using var cancellation = new CancellationTokenSource();

        // Act
        var discovery = bridge.DiscoverBridgeAsync(cancellation.Token);
        await handler.Started.WaitAsync(TestTimeouts.Default);
        await cancellation.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => discovery.WaitAsync(TestTimeouts.Default));
        Assert.Equal(0, _locatorCreations);
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task WhenTheHostAddressAndALocatorFail_ThenTheNextLocatorRuns()
    {
        // Arrange
        var handler = new FakeHandler(_ => throw new HttpRequestException("Connection refused"));
        var failingLocator = new FakeLocator { Exception = new HttpRequestException("429") };
        using var bridge = CreateBridge(() => handler, HostAddress, failingLocator, _locator);

        // Act
        var located = await bridge.DiscoverBridgeAsync(CancellationToken.None);

        // Assert
        Assert.Equal(DiscoveredAddress, located?.IpAddress);
        Assert.Equal(1, failingLocator.Calls);
        Assert.Equal(2, _logger.Warnings.Count);
    }

    [Fact]
    public async Task WhenTheBridgeAtTheHostAddressIsVerified_ThenOnlyLaterRequestsContainTheAppKey()
    {
        // Arrange
        await using var server = await FakeHueBridgeServer.StartAsync(
            response => response.WriteAsync($$"""{"bridgeid":"{{BridgeId.ToUpperInvariant()}}"}"""));
        using var bridge = CreateBridge(HueBridgeIdentity.CreateHandler, server.HostAddress);

        // Act
        await bridge.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => server.Requests.Count >= 2);
        await bridge.StopAsync(CancellationToken.None);

        // Assert
        var requests = server.Requests.ToArray();
        Assert.Equal(("/api/config", null), requests[0]);
        Assert.All(requests[1..], request => Assert.Equal(AppKey, request.AppKey));
    }

    [Fact]
    public async Task WhenAnotherBridgeIsAtTheHostAddress_ThenTheAppKeyIsNotSentThere()
    {
        // Arrange
        await using var server = await FakeHueBridgeServer.StartAsync(
            response => response.WriteAsync($$"""{"bridgeid":"{{OtherBridgeId}}"}"""));
        using var bridge = CreateBridge(HueBridgeIdentity.CreateHandler, server.HostAddress);

        // Act
        await bridge.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => bridge.StatusMessage == "Bridge not found on network");
        await bridge.StopAsync(CancellationToken.None);

        // Assert
        Assert.Equal(("/api/config", null), Assert.Single(server.Requests));
    }

    [Fact]
    public async Task WhenTheHostAddressAnswersWithARedirect_ThenItIsNotFollowed()
    {
        // Arrange
        await using var server = await FakeHueBridgeServer.StartAsync(response =>
        {
            response.Redirect("/redirected");
            return Task.CompletedTask;
        });
        using var bridge = CreateBridge(HueBridgeIdentity.CreateHandler, server.HostAddress, _locator);

        // Act & Assert
        await AssertLocatorsRunAfterOneWarningAsync(bridge);
        Assert.Equal(("/api/config", null), Assert.Single(server.Requests));
    }

    [Theory]
    [InlineData("192.0.2.10")]
    [InlineData("192.0.2.10:8443")]
    [InlineData("hue.example.com")]
    [InlineData("hue")]
    [InlineData("[2001:db8::1]")]
    [InlineData("[2001:db8::1]:8443")]
    public void WhenAHostAddressIsValid_ThenTheBridgeIdIsRequestedWhereTheHueApiConnects(string hostAddress)
    {
        // Arrange
        using var httpClient = new HttpClient();
        _ = new LocalHueApi(hostAddress, null, httpClient);

        // Act
        var baseAddress = HueBridgeIdentity.TryCreateBaseAddress(hostAddress);

        // Assert
        Assert.NotNull(baseAddress);
        Assert.Equal(httpClient.BaseAddress, baseAddress);
        Assert.Null(HueBridge.ValidateHostAddress(hostAddress));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(" 192.0.2.10 ")]
    public void WhenAHostAddressIsBlankOrPadded_ThenItIsValid(string? hostAddress)
    {
        // Act & Assert
        Assert.Null(HueBridge.ValidateHostAddress(hostAddress));
    }

    [Theory]
    [InlineData("https://192.0.2.10")]
    [InlineData("http://192.0.2.10/")]
    [InlineData("192.0.2.10/")]
    [InlineData("192.0.2.10/path")]
    [InlineData("192.0.2.10\\path")]
    [InlineData("192.0.2.10?query")]
    [InlineData("192.0.2.10#fragment")]
    [InlineData("user@192.0.2.10")]
    [InlineData("192.0.2.10 other")]
    [InlineData("192.0.2.10:port")]
    [InlineData("192.0.2.10:65536")]
    [InlineData("2001:db8::1")]
    public void WhenAHostAddressIsInvalid_ThenValidationFails(string hostAddress)
    {
        // Act & Assert
        Assert.NotNull(HueBridge.ValidateHostAddress(hostAddress));
    }

    private HueBridge CreateBridge(HttpMessageHandler handler, string? hostAddress = HostAddress) =>
        CreateBridge(() => handler, hostAddress, _locator);

    private HueBridge CreateBridge(
        Func<HttpMessageHandler> createIdentityHandler, string? hostAddress, params IBridgeLocator[] locators) =>
        new(
            _logger,
            createIdentityHandler,
            () =>
            {
                _locatorCreations++;
                return locators;
            },
            _timeProvider)
        {
            BridgeId = BridgeId,
            AppKey = AppKey,
            HostAddress = hostAddress
        };

    private async Task AssertLocatorsRunAfterOneWarningAsync(HueBridge bridge)
    {
        var hostAddress = bridge.HostAddress;

        var located = await bridge.DiscoverBridgeAsync(CancellationToken.None);

        Assert.Equal(DiscoveredAddress, located?.IpAddress);
        Assert.Equal(1, _locator.Calls);
        Assert.Contains(hostAddress!, Assert.Single(_logger.Warnings), StringComparison.Ordinal);
        Assert.Equal(hostAddress, bridge.HostAddress);
    }

    private static Task<HttpResponseMessage> AnswerBridgeId(string bridgeId, HttpStatusCode statusCode = HttpStatusCode.OK) =>
        Answer($$"""{"name":"Hue Bridge","bridgeid":"{{bridgeId}}","modelid":"BSB002"}""", statusCode);

    private static Task<HttpResponseMessage> Answer(string content, HttpStatusCode statusCode = HttpStatusCode.OK) =>
        Task.FromResult(new HttpResponseMessage(statusCode) { Content = new StringContent(content) });

    /// <summary>Answers only with the headers, or not at all, until the request is canceled.</summary>
    private static async Task<HttpResponseMessage> Hang(bool answersHeaders, CancellationToken cancellationToken)
    {
        if (!answersHeaders)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        return new HttpResponseMessage { Content = new StreamContent(new Pipe().Reader.AsStream()) };
    }

    private sealed class FakeHandler(Func<CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        private readonly TaskCompletionSource<CancellationToken> _started =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Completes with the cancellation token of the first request.</summary>
        public Task<CancellationToken> Started => _started.Task;

        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            _started.TrySetResult(cancellationToken);
            return answer(cancellationToken);
        }
    }

    private sealed class FakeLocator : IBridgeLocator
    {
        public int Calls { get; private set; }

        public Exception? Exception { get; init; }

        public Task<IEnumerable<LocatedBridge>> LocateBridgesAsync(TimeSpan timeout) => throw new NotSupportedException();

        public Task<IEnumerable<LocatedBridge>> LocateBridgesAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return Exception is not null
                ? Task.FromException<IEnumerable<LocatedBridge>>(Exception)
                : Task.FromResult<IEnumerable<LocatedBridge>>([new LocatedBridge(BridgeId, DiscoveredAddress, null)]);
        }
    }
}
