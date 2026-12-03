using System.Net;
using HomeBlaze.Authorization;
using Microsoft.Extensions.Time.Testing;
using Microsoft.Net.Http.Headers;
using Xunit;

namespace HomeBlaze.Authentication.Blazor.Tests;

public class KeepAliveEndpointTests
{
    [Fact]
    public async Task WhenASignedInSessionRequestsTheKeepAlive_ThenItAnswersNoContentThatIsNotCached()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        await AddKidAsync(host);
        using var browser = host.CreateBrowser();
        await host.SignInAsync(browser, "kid");

        // Act
        using var response = await browser.GetAsync(AccountEndpoints.KeepAlivePath);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task WhenAPersistentSessionRequestsTheKeepAliveAfterHalfItsLifetime_ThenItsCookieIsRenewedWithALaterExpiry()
    {
        // Arrange
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var host = await AuthenticationTestHost.StartAsync(time);
        using var browser = await SignInWithPasswordAsync(host, rememberMe: true);
        var signedInExpiry = time.GetUtcNow().AddDays(14);
        time.Advance(TimeSpan.FromDays(8));

        // Act
        using var response = await browser.GetAsync(AccountEndpoints.KeepAlivePath);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var renewed = Assert.Single(GetSessionCookies(response));
        Assert.Equal(time.GetUtcNow().AddDays(14), renewed.Expires!.Value, TimeSpan.FromSeconds(1));
        Assert.True(renewed.Expires > signedInExpiry);
        Assert.True(browser.IsSessionCookiePersistent);
    }

    [Fact]
    public async Task WhenAPersistentSessionRequestsTheKeepAliveWithinTheStampInterval_ThenItsCookieIsNotRewritten()
    {
        // Arrange
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var host = await AuthenticationTestHost.StartAsync(time);
        using var browser = await SignInWithPasswordAsync(host, rememberMe: true);
        // Within the interval of the stamp check, whose check renews the cookie as well, and long before half the lifetime.
        time.Advance(TimeSpan.FromMinutes(4));

        // Act
        using var response = await browser.GetAsync(AccountEndpoints.KeepAlivePath);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(GetSessionCookies(response));
    }

    [Fact]
    public async Task WhenASessionWithoutKeepMeSignedInRequestsTheKeepAliveAfterHalfItsLifetime_ThenItsRenewedCookieStaysABrowserSessionCookie()
    {
        // Arrange
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var host = await AuthenticationTestHost.StartAsync(time);
        using var browser = await SignInWithPasswordAsync(host, rememberMe: false);
        time.Advance(TimeSpan.FromDays(8));

        // Act
        using var response = await browser.GetAsync(AccountEndpoints.KeepAlivePath);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var renewed = Assert.Single(GetSessionCookies(response));
        Assert.Null(renewed.Expires);
        Assert.False(browser.IsSessionCookiePersistent);
    }

    [Theory]
    [InlineData("reset")]
    [InlineData("lock")]
    [InlineData("remove")]
    [InlineData("password change")]
    [InlineData("sign-out")]
    public async Task WhenTheSessionEnded_ThenTheKeepAliveRefusesItWith401WithoutARedirectOrACookie(string change)
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        using var browser = await SignInWithPasswordAsync(host, rememberMe: true);
        await EndSessionAsync(host, browser, change);

        // Act
        using var response = await browser.GetAsync(AccountEndpoints.KeepAlivePath);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Empty(GetSessionCookies(response));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAVisitorWhoIsNotSignedInRequestsTheKeepAlive_ThenItIsRefusedWith401WithoutARedirect(bool anonymousHasRoles)
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync(anonymousRoles: anonymousHasRoles ? [BuiltInRoles.ReaderName] : null);
        using var browser = host.CreateBrowser();

        // Act
        using var response = await browser.GetAsync(AccountEndpoints.KeepAlivePath);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    private static async Task AddKidAsync(AuthenticationTestHost host)
    {
        var added = await host.AdministrationAsAdmin.AddUserAsync("kid", null, [BuiltInRoles.ReaderName], CancellationToken.None);
        Assert.True(added.Succeeded, added.Error);
    }

    // Through the sign-in endpoint as the dialog does, which alone makes the session persistent with "keep me signed in".
    private static async Task<TestBrowser> SignInWithPasswordAsync(AuthenticationTestHost host, bool rememberMe)
    {
        await AddKidAsync(host);
        await host.SetPasswordAsync("kid", AccountTestForms.Password);
        var browser = host.CreateBrowser();
        using var response = await AccountTestForms.SignInAsync(browser, "kid", AccountTestForms.Password, rememberMe: rememberMe);
        Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(response));
        Assert.Equal(rememberMe, browser.IsSessionCookiePersistent);
        return browser;
    }

    private static async Task EndSessionAsync(AuthenticationTestHost host, TestBrowser browser, string change)
    {
        var administration = host.AdministrationAsAdmin;
        switch (change)
        {
            case "reset":
                Assert.True((await administration.ResetPasswordAsync("kid", CancellationToken.None)).Succeeded);
                break;
            case "lock":
                Assert.True((await administration.SetLockedAsync("kid", true, CancellationToken.None)).Succeeded);
                break;
            case "remove":
                Assert.True((await administration.RemoveAsync("kid", CancellationToken.None)).Succeeded);
                break;
            case "password change":
                // From another browser, as the browser that changes it gets a new cookie.
                using (var otherBrowser = host.CreateBrowser())
                {
                    Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(await AccountTestForms.SignInAsync(otherBrowser, "kid", AccountTestForms.Password)));
                    var changed = await AccountTestForms.SetPasswordAsync(otherBrowser, "another correct horse", currentPassword: AccountTestForms.Password);
                    Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(changed));
                }

                break;
            default:
                var hiddenFields = await browser.GetHiddenFieldsAsync(AntiforgeryTestPage.Path);
                using (var signedOut = await browser.PostAsync(AccountEndpoints.LogoutPath, hiddenFields))
                {
                    Assert.Equal(HttpStatusCode.Redirect, signedOut.StatusCode);
                }

                break;
        }
    }

    private static List<SetCookieHeaderValue> GetSessionCookies(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var setCookies)
            ? [.. SetCookieHeaderValue.ParseList([.. setCookies]).Where(cookie => cookie.Name == TestBrowser.SessionCookieName)]
            : [];
}
