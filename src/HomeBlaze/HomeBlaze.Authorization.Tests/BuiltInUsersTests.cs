using Xunit;

namespace HomeBlaze.Authorization.Tests;

public class BuiltInUsersTests
{
    [Theory]
    [InlineData("anonymous")]
    [InlineData("mcp")]
    public void WhenAUserNameIsABuiltInName_ThenItIsBuiltIn(string name)
    {
        // Act & Assert
        Assert.True(BuiltInUsers.IsBuiltIn(name));
    }

    [Theory]
    [InlineData("mom")]
    [InlineData("MCP")]
    [InlineData("Anonymous")]
    public void WhenAUserNameIsNotExactlyABuiltInName_ThenItIsNotBuiltIn(string name)
    {
        // Act & Assert
        Assert.False(BuiltInUsers.IsBuiltIn(name));
    }
}
