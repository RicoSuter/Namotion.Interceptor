using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using HomeBlaze.Virtual.Http;
using HomeBlaze.Virtual.Tests.Testing;
using Microsoft.Extensions.Time.Testing;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Virtual.Tests.Http;

public class HttpSourceReaderTests
{
    private const string Url = "http://meter.local/status?token=secret";
    private const int MaximumBytes = 1_048_576;

    private readonly TestHttpHandler _handler = new();
    private readonly FakeTimeProvider _time = new();

    private HttpSourceReader CreateReader() =>
        new(new HttpClient(_handler) { Timeout = Timeout.InfiniteTimeSpan }, _time);

    // With the handler of the product, which reads the response from a connection without a network.
    private HttpSourceReader CreateConnectedReader(string headers, byte[] body)
    {
        var handler = HttpSourceReader.CreateHandler();
        handler.ConnectCallback = (_, _) => ValueTask.FromResult<Stream>(
            new TestConnection([.. Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {body.Length}\r\n{headers}\r\n\r\n"), .. body]));
        return new HttpSourceReader(new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan }, _time);
    }

    private static byte[] Compress(string text)
    {
        using var buffer = new MemoryStream();
        using (var compression = new GZipStream(buffer, CompressionLevel.Optimal))
        {
            compression.Write(Encoding.UTF8.GetBytes(text));
        }

        return buffer.ToArray();
    }

    private async Task<string> ReadErrorAsync(HttpSourceReader? reader = null)
    {
        var exception = await Assert.ThrowsAsync<HttpSourceException>(() => (reader ?? CreateReader()).ReadAsync(new Uri(Url), CancellationToken.None));
        Assert.DoesNotContain("secret", exception.Message);
        Assert.False(exception.IsUnexpected);
        return exception.Message;
    }

    private static HttpResponseMessage Redirect(HttpStatusCode statusCode, string? location)
    {
        var response = new HttpResponseMessage(statusCode);
        response.Headers.Location = location is null ? null : new Uri(location, UriKind.RelativeOrAbsolute);
        return response;
    }

    [Fact]
    public async Task WhenTheAnswerIsJson_ThenItIsReturned()
    {
        // Arrange
        _handler.Answer(Url, """{"power":52.5}""");

        // Act
        using var document = await CreateReader().ReadAsync(new Uri(Url), CancellationToken.None);

        // Assert
        Assert.Equal(52.5m, document.RootElement.GetProperty("power").GetDecimal());
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, "The server answered 500.")]
    [InlineData(HttpStatusCode.Unauthorized, "The server answered 401.")]
    [InlineData(HttpStatusCode.NotModified, "The server answered 304.")]
    public async Task WhenTheStatusIsNoSuccess_ThenTheErrorNamesIt(HttpStatusCode statusCode, string expected)
    {
        // Arrange
        _handler.Answer(Url, """{"power":1}""", statusCode);

        // Act & Assert
        Assert.Equal(expected, await ReadErrorAsync());
    }

    [Theory]
    [InlineData("https://user:secret@other.local:8443/login/?token=secret#secret", "The server answered 302, a redirect to another host, which is not followed.")]
    [InlineData("https://METER.local/status?token=secret", "The server answered 302, a redirect to https on the same host, which is not followed.")]
    [InlineData("http://meter.local:8080/status?token=secret", "The server answered 302, a redirect to another port on the same host, which is not followed.")]
    [InlineData("/status/?token=secret", "The server answered 302, a redirect to another path on the same host, which is not followed.")]
    [InlineData("data:secret", "The server answered 302.")]
    [InlineData(null, "The server answered 302.")]
    public async Task WhenTheServerRedirects_ThenTheErrorDoesNotNameTheTarget(string? location, string expected)
    {
        // Arrange
        _handler.Answer(Url, () => Redirect(HttpStatusCode.Found, location));

        // Act & Assert
        Assert.Equal(expected, await ReadErrorAsync());
        Assert.Equal(1, _handler.GetRequestCount(Url));
    }

    [Theory]
    [InlineData("<html>secret</html>", "The answer is not JSON.")]
    [InlineData("{\"power\":", "The answer is not JSON.")]
    [InlineData("", "The answer is empty.")]
    public async Task WhenTheAnswerIsNoJson_ThenThereIsAnError(string content, string expected)
    {
        // Arrange
        _handler.Answer(Url, content);

        // Act & Assert
        Assert.Equal(expected, await ReadErrorAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenTheAnswerIsTooLarge_ThenThereIsAnError(bool isLengthKnown)
    {
        // Arrange
        var text = "1" + new string(' ', MaximumBytes);
        _handler.Answer(Url, () => new HttpResponseMessage { Content = isLengthKnown ? new StringContent(text) : new TestHttpContent(text) });

        // Act & Assert
        Assert.Equal("The answer is larger than 1 MB.", await ReadErrorAsync());
    }

    [Fact]
    public async Task WhenTheAnswerHasTheLargestSize_ThenItIsReturned()
    {
        // Arrange
        _handler.Answer(Url, "1" + new string(' ', MaximumBytes - 1));

        // Act
        using var document = await CreateReader().ReadAsync(new Uri(Url), CancellationToken.None);

        // Assert
        Assert.Equal(1, document.RootElement.GetInt32());
    }

    [Fact]
    public async Task WhenTheHeadersAreTooLarge_ThenTheErrorDoesNotNameTheLimitOfTheBody()
    {
        // Arrange
        var reader = CreateConnectedReader("X-Large: " + new string('x', 100_000), "1"u8.ToArray());

        // Act & Assert
        Assert.Equal("The headers of the answer are too large.", await ReadErrorAsync(reader));
    }

    [Fact]
    public async Task WhenTheAnswerIsCompressed_ThenItIsReturned()
    {
        // Arrange
        var reader = CreateConnectedReader("Content-Encoding: gzip", Compress("""{"power":52.5}"""));

        // Act
        using var document = await reader.ReadAsync(new Uri(Url), CancellationToken.None);

        // Assert
        Assert.Equal(52.5m, document.RootElement.GetProperty("power").GetDecimal());
    }

    [Fact]
    public async Task WhenACompressedAnswerIsTooLarge_ThenTheLimitCountsTheDecompressedBytes()
    {
        // Arrange
        var body = Compress("1" + new string(' ', MaximumBytes));
        var reader = CreateConnectedReader("Content-Encoding: gzip", body);

        // Act & Assert
        Assert.True(body.Length < 10_000);
        Assert.Equal("The answer is larger than 1 MB.", await ReadErrorAsync(reader));
    }

    [Theory]
    [InlineData("gzip")]
    [InlineData("deflate")]
    [InlineData("br")]
    public async Task WhenACompressedAnswerIsBroken_ThenItIsNoJson(string encoding)
    {
        // Arrange
        var reader = CreateConnectedReader($"Content-Encoding: {encoding}", """{"power":52.5}"""u8.ToArray());

        // Act & Assert
        Assert.Equal("The answer is not JSON.", await ReadErrorAsync(reader));
    }

    [Fact]
    public async Task WhenThereIsNoAnswerInTime_ThenThereIsAnError()
    {
        // Arrange
        _handler.Hold(Url);
        var error = ReadErrorAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => _handler.GetRequestCount(Url) == 1);

        // Act
        _time.Advance(TimeSpan.FromSeconds(9.9));
        var isWaiting = !error.IsCompleted;
        _time.Advance(TimeSpan.FromSeconds(0.1));

        // Assert
        Assert.True(isWaiting);
        Assert.Equal("No answer within 10 seconds.", await error.WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenTheBodyDoesNotEndInTime_ThenThereIsAnError()
    {
        // Arrange
        var isBodyRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _handler.Answer(Url, () => new HttpResponseMessage { Content = new StreamContent(new EndlessStream(isBodyRequested)) });
        var error = ReadErrorAsync();
        await isBodyRequested.Task.WaitAsync(TestTimeouts.Default);

        // Act
        _time.Advance(TimeSpan.FromSeconds(10));

        // Assert
        Assert.Equal("No answer within 10 seconds.", await error.WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenTheHandlerGivesUpConnecting_ThenItIsNoAnswerInTime()
    {
        // Arrange
        _handler.Answer(Url, () => throw new TaskCanceledException("meter.local", new TimeoutException()));

        // Act & Assert
        Assert.Equal("No answer within 10 seconds.", await ReadErrorAsync());
    }

    [Theory]
    [InlineData(HttpRequestError.ConnectionError, SocketError.ConnectionRefused, "The connection failed, as the server refused it.")]
    [InlineData(HttpRequestError.ConnectionError, SocketError.NetworkUnreachable, "The connection failed.")]
    [InlineData(HttpRequestError.NameResolutionError, SocketError.HostNotFound, "The connection failed, as the host name is unknown.")]
    [InlineData(HttpRequestError.SecureConnectionError, SocketError.Success, "The connection failed, as it could not be secured.")]
    public async Task WhenTheConnectionFails_ThenThereIsAnErrorWithoutTheMessageOfTheException(HttpRequestError requestError, SocketError socketError, string expected)
    {
        // Arrange
        _handler.Answer(Url, () => throw new HttpRequestException(requestError, "secret", new SocketException((int)socketError)));

        // Act & Assert
        Assert.Equal(expected, await ReadErrorAsync());
    }

    [Fact]
    public async Task WhenTheConnectionBreaksInTheBody_ThenThereIsAnError()
    {
        // Arrange
        _handler.Answer(Url, () => new HttpResponseMessage { Content = new TestHttpContent("{", () => throw new IOException("secret")) });

        // Act & Assert
        Assert.Equal("The connection failed.", await ReadErrorAsync());
    }

    [Fact]
    public async Task WhenTheReadFailsUnexpectedly_ThenTheErrorNamesTheTypeAndKeepsTheException()
    {
        // Arrange
        var failure = new InvalidOperationException(Url);
        _handler.Answer(Url, () => throw failure);

        // Act
        var exception = await Assert.ThrowsAsync<HttpSourceException>(() => CreateReader().ReadAsync(new Uri(Url), CancellationToken.None));

        // Assert
        Assert.Equal("The read failed unexpectedly (InvalidOperationException).", exception.Message);
        Assert.Same(failure, exception.InnerException);
        Assert.True(exception.IsUnexpected);
    }

    [Fact]
    public async Task WhenTheCallerCancels_ThenItIsNoFailure()
    {
        // Arrange
        _handler.Hold(Url);
        using var cancellation = new CancellationTokenSource();
        var reading = CreateReader().ReadAsync(new Uri(Url), cancellation.Token);
        await AsyncTestHelpers.WaitUntilAsync(() => _handler.GetRequestCount(Url) == 1);

        // Act
        await cancellation.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);
    }

    [Fact]
    public void WhenTheHandlerIsCreated_ThenItSendsNothingToAnotherHostAndLimitsItsConnections()
    {
        // Act
        using var handler = HttpSourceReader.CreateHandler();

        // Assert
        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseProxy);
        Assert.False(handler.UseCookies);
        Assert.Equal(TimeSpan.FromSeconds(10), handler.ConnectTimeout);
        Assert.Equal(TimeSpan.FromMinutes(2), handler.PooledConnectionLifetime);
    }

    private sealed class EndlessStream(TaskCompletionSource isRead) : MemoryStream
    {
        public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
        {
            isRead.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
    }
}
