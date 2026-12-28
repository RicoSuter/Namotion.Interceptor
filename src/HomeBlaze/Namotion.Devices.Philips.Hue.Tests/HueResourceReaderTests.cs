using System.IO.Pipelines;
using System.Net;
using System.Text.Json;
using HueApi.Models;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.Philips.Hue.Tests.Testing;
using Namotion.Interceptor.Testing;
using Xunit;

namespace Namotion.Devices.Philips.Hue.Tests;

public class HueResourceReaderTests
{
    private const string FirstDevice = """{"id":"00000001-0000-4000-8000-000000000001","type":"device","metadata":{"name":"Kitchen"},"product_data":{"model_id":"LCT015"}}""";
    private const string SecondDevice = """{"id":"00000001-0000-4000-8000-000000000002","type":"device","metadata":{"name":"Hall"},"product_data":{"model_id":"LWA001"}}""";
    private const string InvalidSecondDevice = """{"id":"00000001-0000-4000-8000-000000000002","type":"device","metadata":"invalid","product_data":{"model_id":"LWA001"}}""";

    [Fact]
    public async Task WhenTheBridgeReturnsErrorsInsteadOfData_ThenTheReadIsRejected()
    {
        // Arrange - a rejection must not read as "the bridge has no devices", which would empty the model.
        var handler = new StubHttpMessageHandler
        {
            StatusCode = HttpStatusCode.ServiceUnavailable,
            Body = """{"errors":[{"description":"Rate limit exceeded"}],"data":[]}"""
        };
        using var httpClient = StubHttpMessageHandler.CreateClient(handler);
        var reader = new HueResourceReader<Device>("device", TimeProvider.System);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => reader.ReadAsync(httpClient, CancellationToken.None));
        Assert.Contains("device", exception.Message);
        Assert.Contains("Rate limit exceeded", exception.Message);
    }

    [Fact]
    public async Task WhenTheBridgeReturnsData_ThenTheResourcesAreReturned()
    {
        // Arrange
        var handler = new StubHttpMessageHandler { Body = $$"""{"errors":[],"data":[{{FirstDevice}},{{SecondDevice}}]}""" };
        using var httpClient = StubHttpMessageHandler.CreateClient(handler);
        var reader = new HueResourceReader<Device>("device", TimeProvider.System);

        // Act
        var devices = await reader.ReadAsync(httpClient, CancellationToken.None);

        // Assert
        Assert.Collection(devices,
            device => Assert.Equal(("Kitchen", "LCT015"), (device.Metadata!.Name, device.ProductData.ModelId)),
            device => Assert.Equal(("Hall", "LWA001"), (device.Metadata!.Name, device.ProductData.ModelId)));
    }

    [Fact]
    public async Task WhenTheBridgeReturnsDataAlongsideErrors_ThenTheResourcesAreAccepted()
    {
        // Arrange - the bridge can report errors on the success path too, so a non-empty error list is not on its
        // own a reason to discard a poll that carried usable data.
        var handler = new StubHttpMessageHandler { Body = $$"""{"errors":[{"description":"Partial failure"}],"data":[{{FirstDevice}}]}""" };
        using var httpClient = StubHttpMessageHandler.CreateClient(handler);
        var reader = new HueResourceReader<Device>("device", TimeProvider.System);

        // Act
        var devices = await reader.ReadAsync(httpClient, CancellationToken.None);

        // Assert
        Assert.Single(devices);
    }

    [Fact]
    public async Task WhenTheBridgeReturnsNeitherDataNorErrors_ThenNoResourcesAreReturned()
    {
        // Arrange - a bridge with nothing of a given resource type is a legitimate answer.
        var handler = new StubHttpMessageHandler { Body = """{"errors":[],"data":[]}""" };
        using var httpClient = StubHttpMessageHandler.CreateClient(handler);
        var reader = new HueResourceReader<Device>("device", TimeProvider.System);

        // Act
        var devices = await reader.ReadAsync(httpClient, CancellationToken.None);

        // Assert
        Assert.Empty(devices);
    }

    [Fact]
    public async Task WhenTheBridgeFailsWithoutErrors_ThenTheReadIsRejected()
    {
        // Arrange
        var handler = new StubHttpMessageHandler { StatusCode = HttpStatusCode.InternalServerError, Body = """{"errors":[],"data":[]}""" };
        using var httpClient = StubHttpMessageHandler.CreateClient(handler);
        var reader = new HueResourceReader<Device>("device", TimeProvider.System);

        // Act & Assert
        await Assert.ThrowsAsync<HttpRequestException>(() => reader.ReadAsync(httpClient, CancellationToken.None));
    }

    [Fact]
    public async Task WhenTheBridgeAnswersWithAnHtmlPage_ThenTheReadIsRejected()
    {
        // Arrange - the rate limiter answers 429 with an HTML error page.
        var handler = new StubHttpMessageHandler
        {
            StatusCode = HttpStatusCode.TooManyRequests,
            Body = "<html><body>Too many requests</body></html>",
            MediaType = "text/html"
        };
        using var httpClient = StubHttpMessageHandler.CreateClient(handler);
        var reader = new HueResourceReader<Device>("device", TimeProvider.System);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => reader.ReadAsync(httpClient, CancellationToken.None));
        Assert.Equal(HttpStatusCode.TooManyRequests, exception.StatusCode);
    }

    [Fact]
    public async Task WhenTheBridgeAnswersWithoutData_ThenTheReadIsRejected()
    {
        // Arrange
        var handler = new StubHttpMessageHandler { Body = "{}" };
        using var httpClient = StubHttpMessageHandler.CreateClient(handler);
        var reader = new HueResourceReader<Device>("device", TimeProvider.System);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => reader.ReadAsync(httpClient, CancellationToken.None));
        Assert.Contains("device", exception.Message);
    }

    [Fact]
    public async Task WhenTheBodyDoesNotArriveWithinTheTimeout_ThenTheReadTimesOut()
    {
        // Arrange - the timeout of the HttpClient covers only the headers, so the reader bounds the body with it too.
        var timeProvider = new FakeTimeProvider();
        var body = new Pipe();
        var handler = new StubHttpMessageHandler { BodyStream = body.Reader.AsStream() };
        using var httpClient = StubHttpMessageHandler.CreateClient(handler);
        var reader = new HueResourceReader<Device>("device", timeProvider);

        // Act
        var read = reader.ReadAsync(httpClient, CancellationToken.None);
        timeProvider.Advance(httpClient.Timeout);

        // Assert
        var exception = await Assert.ThrowsAsync<TimeoutException>(() => read.WaitAsync(TestTimeouts.Default));
        Assert.Contains("device", exception.Message);
    }

    [Fact]
    public async Task WhenTheCallerCancelsWhileTheBodyIsRead_ThenTheReadIsCanceled()
    {
        // Arrange - a shutdown or reconnect must not read as a timeout, which the polling loop counts as a failure.
        // The writer of a pipe that pauses at one unread byte waits until the reader has taken the first byte.
        var body = new Pipe(new PipeOptions(pauseWriterThreshold: 1, resumeWriterThreshold: 1));
        var handler = new StubHttpMessageHandler { BodyStream = body.Reader.AsStream() };
        using var httpClient = StubHttpMessageHandler.CreateClient(handler);
        using var cancellation = new CancellationTokenSource();
        var reader = new HueResourceReader<Device>("device", TimeProvider.System);

        // Act
        var read = reader.ReadAsync(httpClient, cancellation.Token);
        await body.Writer.WriteAsync("{"u8.ToArray()).AsTask().WaitAsync(TestTimeouts.Default);
        await cancellation.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenTheBridgeRefusesTheApplicationKey_ThenTheReadThrowsUnauthorized()
    {
        // Arrange
        var handler = new StubHttpMessageHandler { StatusCode = HttpStatusCode.Forbidden };
        using var httpClient = StubHttpMessageHandler.CreateClient(handler);
        var reader = new HueResourceReader<Device>("device", TimeProvider.System);

        // Act & Assert
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => reader.ReadAsync(httpClient, CancellationToken.None));
    }

    [Fact]
    public async Task WhenAnItemIsUnchanged_ThenTheResourceOfThePreviousReadIsReturned()
    {
        // Arrange
        var handler = new StubHttpMessageHandler { Body = $$"""{"errors":[],"data":[{{FirstDevice}},{{SecondDevice}}]}""" };
        using var httpClient = StubHttpMessageHandler.CreateClient(handler);
        var reader = new HueResourceReader<Device>("device", TimeProvider.System);
        var first = await reader.ReadAsync(httpClient, CancellationToken.None);
        handler.Body = $$"""{"errors":[],"data":[{{FirstDevice}},{{SecondDevice.Replace("Hall", "Hallway")}}]}""";

        // Act
        var second = await reader.ReadAsync(httpClient, CancellationToken.None);

        // Assert
        Assert.Same(first[0], second[0]);
        Assert.NotSame(first[1], second[1]);
        Assert.Equal("Hallway", second[1].Metadata!.Name);
    }

    [Fact]
    public async Task WhenAnItemIsRemovedAndAddedAgain_ThenItIsReadAgain()
    {
        // Arrange - a removed item is dropped from the cache, so it does not keep its resource alive.
        var handler = new StubHttpMessageHandler { Body = $$"""{"errors":[],"data":[{{FirstDevice}}]}""" };
        using var httpClient = StubHttpMessageHandler.CreateClient(handler);
        var reader = new HueResourceReader<Device>("device", TimeProvider.System);
        var first = await reader.ReadAsync(httpClient, CancellationToken.None);
        handler.Body = """{"errors":[],"data":[]}""";
        await reader.ReadAsync(httpClient, CancellationToken.None);
        handler.Body = $$"""{"errors":[],"data":[{{FirstDevice}}]}""";

        // Act
        var third = await reader.ReadAsync(httpClient, CancellationToken.None);

        // Assert
        Assert.NotSame(first[0], third[0]);
    }

    [Fact]
    public async Task WhenAReadFails_ThenTheNextReadReusesTheResourcesOfThePreviousRead()
    {
        // Arrange - the second read fails after it has read the first item, which must not replace the cache.
        var handler = new StubHttpMessageHandler { Body = $$"""{"errors":[],"data":[{{FirstDevice}},{{SecondDevice}}]}""" };
        using var httpClient = StubHttpMessageHandler.CreateClient(handler);
        var reader = new HueResourceReader<Device>("device", TimeProvider.System);
        var first = await reader.ReadAsync(httpClient, CancellationToken.None);
        handler.Body = $$"""{"errors":[],"data":[{{FirstDevice}},{{InvalidSecondDevice}}]}""";
        await Assert.ThrowsAsync<JsonException>(() => reader.ReadAsync(httpClient, CancellationToken.None));
        handler.Body = $$"""{"errors":[],"data":[{{FirstDevice}},{{SecondDevice}}]}""";

        // Act
        var third = await reader.ReadAsync(httpClient, CancellationToken.None);

        // Assert
        Assert.Same(first[0], third[0]);
        Assert.Same(first[1], third[1]);
    }

    [Fact]
    public async Task WhenItemsAreReordered_ThenTheirResourcesAreReused()
    {
        // Arrange
        var handler = new StubHttpMessageHandler { Body = $$"""{"errors":[],"data":[{{FirstDevice}},{{SecondDevice}}]}""" };
        using var httpClient = StubHttpMessageHandler.CreateClient(handler);
        var reader = new HueResourceReader<Device>("device", TimeProvider.System);
        var first = await reader.ReadAsync(httpClient, CancellationToken.None);
        handler.Body = $$"""{"errors":[],"data":[{{SecondDevice}},{{FirstDevice}}]}""";

        // Act
        var second = await reader.ReadAsync(httpClient, CancellationToken.None);

        // Assert
        Assert.Same(first[0], second[1]);
        Assert.Same(first[1], second[0]);
    }
}
