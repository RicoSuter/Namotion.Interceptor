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
        using var browser = await SignInPersistentlyAsync(host);
        var signedInExpiry = time.GetUtcNow().AddDays(14);
        time.Advance(TimeSpan.FromDays(8));

        // Act
        using var response = await browser.GetAsync(AccountEndpoints.KeepAlivePath);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var renewed = Assert.Single(GetSessionCookies(response));
        Assert.Equal(time.GetUtcNow().AddDays(14), renewed.Expires!.Value, TimeSpan.FromSeconds(1));
        Assert.True(renewed.Expires > signedInExpiry);
        Assert.True(browser.IsSessionCookiePersistent);
    }

    [Fact]
    public async Task WhenAnEndedSessionRequestsTheKeepAlive_ThenItAnswersNoContentWithoutACookie()
    {
        // Arrange
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var host = await AuthenticationTestHost.StartAsync(time);
        using var browser = await SignInPersistentlyAsync(host);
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
    public async Task WhenAVisitorWhoIsNotSignedInRequestsTheKeepAlive_ThenItAnswersNoContentWithoutARedirectOrACookie()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        using var browser = host.CreateBrowser();

        // Act
        using var response = await browser.GetAsync(AccountEndpoints.KeepAlivePath);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Empty(GetSessionCookies(response));
    }

    // Through the sign-in endpoint with "keep me signed in", as the dialog does.
    private static async Task<TestBrowser> SignInPersistentlyAsync(AuthenticationTestHost host)
    {
        var added = await host.AdministrationAsAdmin.AddUserAsync("kid", null, [BuiltInRoles.ReaderName], CancellationToken.None);
        Assert.True(added.Succeeded, added.Error);
        await host.SetPasswordAsync("kid", AccountTestForms.Password);
        var browser = host.CreateBrowser();
        using var response = await AccountTestForms.SignInAsync(browser, "kid", AccountTestForms.Password, rememberMe: true);
        Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(response));
        Assert.True(browser.IsSessionCookiePersistent);
        return browser;
    }

    private static List<SetCookieHeaderValue> GetSessionCookies(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var setCookies)
            ? [.. SetCookieHeaderValue.ParseList([.. setCookies]).Where(cookie => cookie.Name == TestBrowser.SessionCookieName)]
            : [];
}
