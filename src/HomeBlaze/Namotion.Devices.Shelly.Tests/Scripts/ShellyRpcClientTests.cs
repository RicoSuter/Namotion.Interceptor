using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Namotion.Devices.Shelly.Authentication;
using Namotion.Devices.Shelly.Scripts;
using Namotion.Devices.Shelly.Tests.Testing;
using Xunit;

namespace Namotion.Devices.Shelly.Tests.Scripts;

public class ShellyRpcClientTests
{
    [Theory]
    [InlineData("Script.List", true)]
    [InlineData("Script.GetCode", true)]
    [InlineData("Script.Create", false)]
    [InlineData("Script.PutCode", false)]
    [InlineData("Script.SetConfig", false)]
    [InlineData("Script.Start", false)]
    [InlineData("Script.Stop", false)]
    [InlineData("Script.Delete", false)]
    public void WhenMethodIsClassified_ThenOnlyReadsArePolls(string method, bool isPoll)
    {
        // Act
        var kind = ShellyRpcClient.GetKind(method);

        // Assert
        Assert.Equal(isPoll ? ShellyRequestKind.Poll : ShellyRequestKind.Command, kind);
    }

    [Fact]
    public async Task WhenCallSucceeds_ThenPostsJsonRpcToRpcEndpointAndReturnsResult()
    {
        // Arrange
        HttpRequestMessage? capturedRequest = null;
        string? capturedBody = null;
        var handler = new StubHandler(async request =>
        {
            capturedRequest = request;
            capturedBody = await request.Content!.ReadAsStringAsync();
            return Json("""{ "id": 1, "result": { "id": 3 } }""");
        });
        using var client = new HttpClient(handler);
        var rpc = FakeShellyScriptDevice.CreateRpcClient(client);

        // Act
        var result = await rpc.CallAsync("Script.Create", new JsonObject { ["name"] = "Test" }, CancellationToken.None);

        // Assert
        Assert.Equal(HttpMethod.Post, capturedRequest!.Method);
        Assert.Equal("http://shelly.test/rpc", capturedRequest.RequestUri!.ToString());
        var body = JsonNode.Parse(capturedBody!)!;
        Assert.Equal("Script.Create", body["method"]!.GetValue<string>());
        Assert.Equal("Test", body["params"]!["name"]!.GetValue<string>());
        Assert.Equal(3, result.GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task WhenResponseHasErrorObject_ThenThrowsWithCodeAndMessage()
    {
        // Arrange
        using var client = new HttpClient(new StubHandler(_ => Task.FromResult(
            Json("""{ "id": 1, "error": { "code": -105, "message": "Argument 'id', value 9 not found!" } }"""))));
        var rpc = FakeShellyScriptDevice.CreateRpcClient(client);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ShellyRpcException>(() => rpc.CallAsync("Script.GetCode", null, CancellationToken.None));
        Assert.Equal(-105, exception.Code);
        Assert.False(exception.IsMethodNotFound);
        Assert.Contains("value 9 not found", exception.Message);
    }

    [Fact]
    public async Task WhenMethodIsUnknown_ThenThrowsMethodNotFound()
    {
        // Arrange
        using var client = new HttpClient(new StubHandler(_ => Task.FromResult(
            Json("""{ "id": 1, "error": { "code": 404, "message": "No handler for Script.List" } }"""))));
        var rpc = FakeShellyScriptDevice.CreateRpcClient(client);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ShellyRpcException>(() => rpc.CallAsync("Script.List", null, CancellationToken.None));
        Assert.True(exception.IsMethodNotFound);
    }

    [Fact]
    public async Task WhenHttpStatusIsNotFound_ThenThrowsMethodNotFound()
    {
        // Arrange
        using var client = new HttpClient(new StubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound))));
        var rpc = FakeShellyScriptDevice.CreateRpcClient(client);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ShellyRpcException>(() => rpc.CallAsync("Script.List", null, CancellationToken.None));
        Assert.True(exception.IsMethodNotFound);
    }

    [Fact]
    public async Task WhenHttpStatusIsServerError_ThenThrowsHttpRequestException()
    {
        // Arrange
        using var client = new HttpClient(new StubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError))));
        var rpc = FakeShellyScriptDevice.CreateRpcClient(client);

        // Act & Assert
        await Assert.ThrowsAsync<HttpRequestException>(() => rpc.CallAsync("Script.List", null, CancellationToken.None));
    }

    [Fact]
    public async Task WhenParameterContainsQuote_ThenBodyEscapesItWithBackslashAndRoundTrips()
    {
        // Arrange
        string? capturedBody = null;
        using var client = new HttpClient(new StubHandler(async request =>
        {
            capturedBody = await request.Content!.ReadAsStringAsync();
            return Json("""{ "id": 1, "result": {} }""");
        }));
        var rpc = FakeShellyScriptDevice.CreateRpcClient(client);

        // Act
        await rpc.CallAsync("Script.PutCode", new JsonObject { ["code"] = "print(\"a\");" }, CancellationToken.None);

        // Assert
        Assert.Contains("\\\"", capturedBody);
        Assert.DoesNotContain("\\u0022", capturedBody);
        Assert.Equal("print(\"a\");", JsonNode.Parse(capturedBody!)!["params"]!["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task WhenParametersAreNull_ThenRequestHasNoParams()
    {
        // Arrange
        string? capturedBody = null;
        using var client = new HttpClient(new StubHandler(async request =>
        {
            capturedBody = await request.Content!.ReadAsStringAsync();
            return Json("""{ "id": 1, "result": {} }""");
        }));
        var rpc = FakeShellyScriptDevice.CreateRpcClient(client);

        // Act
        await rpc.CallAsync("Script.List", null, CancellationToken.None);

        // Assert
        Assert.Null(JsonNode.Parse(capturedBody!)!["params"]);
    }

    [Fact]
    public async Task WhenResponseHasNoResult_ThenReturnsUndefinedElement()
    {
        // Arrange
        using var client = new HttpClient(new StubHandler(_ => Task.FromResult(Json("""{ "id": 1 }"""))));
        var rpc = FakeShellyScriptDevice.CreateRpcClient(client);

        // Act
        var result = await rpc.CallAsync("Script.Stop", null, CancellationToken.None);

        // Assert
        Assert.Equal(JsonValueKind.Undefined, result.ValueKind);
    }

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            respond(request);
    }
}
