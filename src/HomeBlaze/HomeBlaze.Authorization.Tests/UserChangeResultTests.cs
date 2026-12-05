using Xunit;

namespace HomeBlaze.Authorization.Tests;

public class UserChangeResultTests
{
    [Fact]
    public void WhenAResultWithAnInitialPasswordAndAKeyIsPrinted_ThenNeitherSecretShows()
    {
        // Arrange
        var result = new UserChangeResult(true, null, "INITIAL-PASSWORD-1234", "hb_secret-key");

        // Act
        var text = result.ToString();

        // Assert
        Assert.DoesNotContain("INITIAL-PASSWORD-1234", text);
        Assert.DoesNotContain("hb_secret-key", text);
        Assert.Contains("Succeeded = True", text);
    }
}
