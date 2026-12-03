using System.Net;
using HomeBlaze.Authorization;
using Microsoft.Extensions.Time.Testing;
using Microsoft.Net.Http.Headers;
using Xunit;

namespace HomeBlaze.Authentication.Blazor.Tests;

public class KeepAliveEndpointTests
{
    [Fact]
    public async Task WhenAPersistentSessionRequestsTheKeepAliveAfterHalfItsLifetime_ThenItAnswersNoContentNotCachedAndRenewsTheCookie()
    {
        // Arrange
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var host = await AuthenticationTestHost.StartAsync(time);
        using var browser = await SignInAsync(host, keepSignedIn: true);
        time.Advance(TimeSpan.FromDays(8));

        // Act
        using var response = await browser.GetAsync(AccountEndpoints.KeepAlivePath);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var renewed = Assert.Single(GetSessionCookies(response));
        Assert.Equal(time.GetUtcNow().AddDays(14), renewed.Expires!.Value, TimeSpan.FromSeconds(1));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenASessionRequestsTheKeepAliveAnHourLater_ThenItsCookieIsRenewedAndKeepsItsPersistence(bool keepSignedIn)
    {
        // Arrange
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var host = await AuthenticationTestHost.StartAsync(time);
        using var browser = await SignInAsync(host, keepSignedIn);
        time.Advance(TimeSpan.FromHours(1));

        // Act
        using var response = await browser.GetAsync(AccountEndpoints.KeepAlivePath);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var renewed = Assert.Single(GetSessionCookies(response));
        Assert.Equal(keepSignedIn, renewed.Expires.HasValue);
        Assert.Equal(keepSignedIn, browser.IsSessionCookiePersistent);
    }

    [Fact]
    public async Task WhenAnEndedSessionRequestsTheKeepAlive_ThenItAnswersNoContentWithoutACookie()
    {
        // Arrange
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var host = await AuthenticationTestHost.StartAsync(time);
        using var browser = await SignInAsync(host, keepSignedIn: true);
        Assert.True((await host.AdministrationAsAdmin.SetLockedAsync("kid", true, CancellationToken.None)).Succeeded);
        // Past half the lifetime, where an allowed session would be renewed.
        time.Advance(TimeSpan.FromDays(8));

        // Act
        using var response = await browser.GetAsync(AccountEndpoints.KeepAlivePath);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Empty(GetSessionCookies(response));
    }

    [Fact]
    public async Task WhenAVisitorWhoIsNotSignedInRequestsTheKeepAlive_ThenItAnswersNoContentWithoutACookie()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        using var browser = host.CreateBrowser();

        // Act
        using var response = await browser.GetAsync(AccountEndpoints.KeepAlivePath);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Empty(GetSessionCookies(response));
    }

    // Through the sign-in endpoint as the dialog does, which alone makes the session persistent with "keep me signed in".
    private static async Task<TestBrowser> SignInAsync(AuthenticationTestHost host, bool keepSignedIn)
    {
        var added = await host.AdministrationAsAdmin.AddUserAsync("kid", null, [BuiltInRoles.ReaderName], CancellationToken.None);
        Assert.True(added.Succeeded, added.Error);
        await host.SetPasswordAsync("kid", AccountTestForms.Password);
        var browser = host.CreateBrowser();
        using var response = await AccountTestForms.SignInAsync(browser, "kid", AccountTestForms.Password, rememberMe: keepSignedIn);
        Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(response));
        Assert.Equal(keepSignedIn, browser.IsSessionCookiePersistent);
        return browser;
    }

    private static List<SetCookieHeaderValue> GetSessionCookies(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var setCookies)
            ? [.. SetCookieHeaderValue.ParseList([.. setCookies]).Where(cookie => cookie.Name == TestBrowser.SessionCookieName)]
            : [];
}
