using Bunit;
using HomeBlaze.Authentication.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HomeBlaze.Authentication.Components.Tests;

public sealed class UnencryptedHttpWarningTests : AccountComponentsTestContext
{
    [Theory]
    [InlineData("https://example.com/", true, false)]
    [InlineData("https://example.com/", false, true)]
    [InlineData("http://example.com/", true, true)]
    [InlineData("http://example.com/", false, true)]
    public async Task WhenTheBrowserAndTheServerSawHttps_ThenTheWarningShowsOtherwise(string browserUrl, bool serverSawHttps, bool expectsWarning)
    {
        // Arrange
        await UseGraphAsync(roles: null);
        Services.GetRequiredService<NavigationManager>().NavigateTo(browserUrl);
        Services.GetRequiredService<RequestTransport>().ServerSawHttps = serverSawHttps;

        // Act
        var warning = Render<UnencryptedHttpWarning>();

        // Assert
        Assert.Equal(expectsWarning, warning.FindAll("[data-testid=unencrypted-http-warning]").Count == 1);
    }

    [Theory]
    [InlineData("http://localhost:5390/")]
    [InlineData("http://127.0.0.1:5390/")]
    [InlineData("http://[::1]:5390/")]
    [InlineData("https://localhost/")]
    public async Task WhenTheBrowserAddressIsLoopback_ThenNoWarningShows(string browserUrl)
    {
        // Arrange
        await UseGraphAsync(roles: null);
        Services.GetRequiredService<NavigationManager>().NavigateTo(browserUrl);
        Services.GetRequiredService<RequestTransport>().ServerSawHttps = false;

        // Act
        var warning = Render<UnencryptedHttpWarning>();

        // Assert
        Assert.Empty(warning.FindAll("[data-testid=unencrypted-http-warning]"));
    }

    [Theory]
    [InlineData("http://localhost/", true)]
    [InlineData("http://LOCALHOST:5390/pages/a", true)]
    [InlineData("http://127.0.0.1/", true)]
    [InlineData("http://127.8.9.10/", true)]
    [InlineData("http://[::1]/", true)]
    [InlineData("http://loopback/", false)]
    [InlineData("http://user@loopback/", false)]
    [InlineData("http://localhost.example.com/", false)]
    [InlineData("http://app.localhost/", false)]
    [InlineData("http://127.0.0.1.example.com/", false)]
    [InlineData("http://localhost@example.com/", false)]
    [InlineData("http://example.com/localhost", false)]
    [InlineData("http://192.168.1.10/", false)]
    [InlineData("http://0.0.0.0/", false)]
    [InlineData("http://[fe80::1]/", false)]
    [InlineData("/relative", false)]
    public void WhenAnAddressIsChecked_ThenOnlyLocalhostAndLoopbackAddressesAreLoopback(string url, bool expected)
    {
        // Act
        var isLoopback = UnencryptedHttpWarning.IsLoopback(url);

        // Assert
        Assert.Equal(expected, isLoopback);
    }

    [Fact]
    public async Task WhenNothingIsKnownOfTheRequest_ThenTheWarningShowsOverHttps()
    {
        // Arrange
        await UseGraphAsync(roles: null);
        Services.GetRequiredService<NavigationManager>().NavigateTo("https://example.com/");

        // Act
        var warning = Render<UnencryptedHttpWarning>();

        // Assert
        Assert.Single(warning.FindAll("[data-testid=unencrypted-http-warning]"));
    }
}
