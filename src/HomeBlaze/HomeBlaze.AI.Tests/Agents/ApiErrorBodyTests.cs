using HomeBlaze.AI.Agents;
using Xunit;

namespace HomeBlaze.AI.Tests.Agents;

public class ApiErrorBodyTests
{
    [Fact]
    public void WhenTheBodyHasAnErrorObject_ThenItsMessageAndCodeAreRead()
    {
        // Arrange
        const string body = """{"error":{"message":"Incorrect API key","type":"invalid_request_error","code":"invalid_api_key"}}""";

        // Act
        var message = ApiErrorBody.TryGetMessage(body);
        var code = ApiErrorBody.TryGetCode(body);

        // Assert
        Assert.Equal("Incorrect API key", message);
        Assert.Equal("invalid_api_key", code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("""{"error":"text"}""")]
    [InlineData("""{"error":{"code":null}}""")]
    [InlineData("[1]")]
    public void WhenTheBodyHasNoErrorObject_ThenNothingIsRead(string? body)
    {
        // Act
        var message = ApiErrorBody.TryGetMessage(body);
        var code = ApiErrorBody.TryGetCode(body);

        // Assert
        Assert.Null(message);
        Assert.Null(code);
    }
}
