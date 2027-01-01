using System.Net;
using HomeBlaze.Authentication.Data;
using HomeBlaze.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Namotion.Interceptor.Testing;
using Xunit;

namespace HomeBlaze.Authentication.Components.Tests.Middleware;

/// <summary>The setting <c>Authentication:AutoSignIn</c>, which signs every visitor in as one person.</summary>
public class AutoSignInTests
{
    private const string SignedOut = "[||False]";
    private const string SignedInAsAdmin = "[admin||True]";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task WhenTheSettingIsEmpty_ThenNobodyIsSignedInAndSigningOutSetsNoCookie(string? userName)
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync(settings: userName is null ? null : CreateSettings(userName));
        using var browser = host.CreateBrowser();
        using var signedInBrowser = host.CreateBrowser();
        await host.SignInAsync(signedInBrowser, AdminSeeding.AdminUserName);

        // Act
        var page = await browser.GetStringAsync(IdentityTestPage.Path);
        await SignOutAsync(signedInBrowser, await signedInBrowser.GetHiddenFieldsAsync(AntiforgeryTestPage.Path));

        // Assert
        Assert.Contains(SignedOut, page, StringComparison.Ordinal);
        Assert.False(browser.HasSessionCookie);
        Assert.DoesNotContain(signedInBrowser.CookieNames, name => name.StartsWith("HomeBlaze", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("localhost")]
    [InlineData("LOCALHOST:5192")]
    [InlineData("127.0.0.1")]
    [InlineData("192.168.1.20:5400")]
    [InlineData("[::1]:5400")]
    [InlineData("[fd00::20]")]
    public async Task WhenAPageIsRequestedByLocalhostOrAddress_ThenItRendersSignedInWithASessionThatEndsWithTheBrowser(string hostName)
    {
        // Arrange
        var logger = new RecordingLogger();
        await using var host = await AuthenticationTestHost.StartAsync(settings: CreateSettings(" Admin "), logger: logger);
        using var browser = host.CreateBrowser(host: hostName);

        // Act
        var firstPage = await browser.GetStringAsync(IdentityTestPage.Path);
        var cookie = browser.SessionCookieValue;
        var secondPage = await browser.GetStringAsync(IdentityTestPage.Path);
        var endpoint = await browser.GetAsync("/protected");

        // Assert
        Assert.Contains(SignedInAsAdmin, firstPage, StringComparison.Ordinal);
        Assert.Contains(SignedInAsAdmin, secondPage, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, endpoint.StatusCode);
        Assert.NotNull(cookie);
        Assert.Equal(cookie, browser.SessionCookieValue);
        Assert.False(browser.IsSessionCookiePersistent);
        Assert.NotNull(host.GetUser(AdminSeeding.AdminUserName).LastLogin);
        Assert.Single(logger.Entries, entry => entry.Message == "The user admin signed in from 127.0.0.1.");
    }

    [Theory]
    [InlineData("evil.example")]
    [InlineData("localhost.evil.example")]
    [InlineData("127.0.0.1.evil.example")]
    [InlineData("homeblaze")]
    public async Task WhenAPageIsRequestedByAnotherHostName_ThenNobodyIsSignedIn(string hostName)
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync(settings: CreateSettings(AdminSeeding.AdminUserName));
        using var browser = host.CreateBrowser(host: hostName);

        // Act
        var page = await browser.GetStringAsync(IdentityTestPage.Path);

        // Assert
        Assert.Contains(SignedOut, page, StringComparison.Ordinal);
        Assert.False(browser.HasSessionCookie);
    }

    [Theory]
    [InlineData("GET", "/protected")]
    [InlineData("GET", "/files/picture.png")]
    [InlineData("GET", "/other.js")]
    [InlineData("GET", "/health")]
    [InlineData("GET", AuthenticationTestHost.EchoPath)]
    [InlineData("GET", AuthenticationTestHost.HubPath)]
    [InlineData("POST", AuthenticationTestHost.HubPath + "/negotiate")]
    [InlineData("GET", AccountEndpoints.KeepAlivePath)]
    [InlineData("POST", AccountEndpoints.SignInPath)]
    [InlineData("POST", AccountEndpoints.LogoutPath)]
    [InlineData("POST", AuthenticationTestHost.McpPath)]
    [InlineData("POST", IdentityTestPage.Path)]
    public async Task WhenSomethingElseThanAPageIsRequested_ThenNobodyIsSignedIn(string method, string path)
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync(settings: CreateSettings(AdminSeeding.AdminUserName));
        using var browser = host.CreateBrowser();

        // Act
        using var response = method == "GET"
            ? await browser.GetAsync(path)
            : await browser.PostAsync(path, new Dictionary<string, string>());

        // Assert
        Assert.False(browser.HasSessionCookie);
    }

    [Fact]
    public async Task WhenTheUserHoldsOneRole_ThenTheVisitorGetsOnlyThatRole()
    {
        // Arrange
        await using var host = await StartWithPersonAsync("kid");
        using var browser = host.CreateBrowser();

        // Act
        var page = await browser.GetStringAsync(IdentityTestPage.Path);

        // Assert
        Assert.Contains("[kid|reader|False]", page, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("nobody")]
    [InlineData(BuiltInUsers.AnonymousName)]
    [InlineData(BuiltInUsers.McpName)]
    public async Task WhenTheUserIsUnknownOrBuiltIn_ThenAWarningSaysSoAndNobodyIsSignedIn(string userName)
    {
        // Arrange
        var logger = new RecordingLogger();
        await using var host = await AuthenticationTestHost.StartAsync(settings: CreateSettings(userName), logger: logger);
        using var browser = host.CreateBrowser();

        // Act
        var page = await browser.GetStringAsync(IdentityTestPage.Path);

        // Assert
        Assert.Contains(SignedOut, page, StringComparison.Ordinal);
        Assert.False(browser.HasSessionCookie);
        Assert.Single(logger.Warnings, warning => warning.Contains("Authentication:AutoSignIn", StringComparison.Ordinal) &&
            warning.Contains($" {userName},", StringComparison.Ordinal) && warning.Contains("nobody is signed in", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("locked by an administrator")]
    [InlineData("locked out after wrong passwords")]
    [InlineData("initial password")]
    public async Task WhenTheUserMayNotSignIn_ThenNobodyIsSignedIn(string state)
    {
        // Arrange
        await using var host = await StartWithPersonAsync("kid");
        if (state == "locked by an administrator")
        {
            Assert.True((await host.AdministrationAsAdmin.SetLockedAsync("kid", true, CancellationToken.None)).Succeeded);
        }
        else if (state == "locked out after wrong passwords")
        {
            await host.LockOutAsync("kid");
        }
        else
        {
            await SetInitialPasswordExpiryAsync(host, "kid", DateTimeOffset.UtcNow.AddHours(1));
        }

        using var browser = host.CreateBrowser();

        // Act
        var page = await browser.GetStringAsync(IdentityTestPage.Path);

        // Assert
        Assert.Contains(SignedOut, page, StringComparison.Ordinal);
        Assert.False(browser.HasSessionCookie);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("kid")]
    public async Task WhenTheSettingNoLongerNamesTheUser_ThenTheirAutomaticSessionEndsAndASignInByHandStays(string? userName)
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync(settings: CreateSettings(AdminSeeding.AdminUserName));
        using var automaticBrowser = host.CreateBrowser();
        using var browser = host.CreateBrowser();
        await automaticBrowser.GetStringAsync(IdentityTestPage.Path);
        await host.SignInAsync(browser, AdminSeeding.AdminUserName);
        using var beforeChange = await automaticBrowser.GetAsync("/protected");

        // Act: as after a restart with another setting, which keeps the keys of the cookies.
        host.Services.GetRequiredService<IOptions<AuthenticationOptions>>().Value.AutoSignIn = userName;
        using var automatic = await automaticBrowser.GetAsync("/protected");
        using var byHand = await browser.GetAsync("/protected");

        // Assert
        Assert.Equal(HttpStatusCode.OK, beforeChange.StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, automatic.StatusCode);
        Assert.Equal(HttpStatusCode.OK, byHand.StatusCode);
    }

    [Fact]
    public async Task WhenTheRootIsRequestedWithAReturnUrl_ThenTheSignedInVisitorIsLedBackToIt()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync(settings: CreateSettings(AdminSeeding.AdminUserName));
        using var browser = host.CreateBrowser();

        // Act
        using var response = await browser.GetAsync("/?ReturnUrl=%2Fprotected");

        // Assert
        Assert.Equal("/protected", TestBrowser.GetRedirectPath(response));
        Assert.True(browser.HasSessionCookie);
        // The page is not rendered, as a page that redirects itself, like the start page, would replace the redirect.
        Assert.Empty(await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task WhenTheSessionEnded_ThenTheNextPageStartsANewOneThatStays()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync(settings: CreateSettings(AdminSeeding.AdminUserName));
        using var browser = host.CreateBrowser();
        await browser.GetStringAsync(IdentityTestPage.Path);
        var endedCookie = browser.SessionCookieValue;
        await host.SetPasswordAsync(AdminSeeding.AdminUserName, AccountTestForms.Password);

        // Act
        var page = await browser.GetStringAsync(IdentityTestPage.Path);
        var newCookie = browser.SessionCookieValue;
        var nextPage = await browser.GetStringAsync(IdentityTestPage.Path);

        // Assert
        Assert.Contains(SignedInAsAdmin, page, StringComparison.Ordinal);
        Assert.Contains(SignedInAsAdmin, nextPage, StringComparison.Ordinal);
        Assert.NotEqual(endedCookie, newCookie);
        Assert.Equal(newCookie, browser.SessionCookieValue);
    }

    [Fact]
    public async Task WhenAnotherPersonIsSignedIn_ThenTheirSessionStays()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync(settings: CreateSettings(AdminSeeding.AdminUserName));
        using var browser = await host.AddSignedInPersonAsync("kid", BuiltInRoles.ReaderName);

        // Act
        var page = await browser.GetStringAsync(IdentityTestPage.Path);

        // Assert
        Assert.Contains("[kid|reader|False]", page, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenThePersonSignsOut_ThenOnlyThatBrowserStaysSignedOutUntilItIsClosed(bool isSessionValid)
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync(settings: CreateSettings(AdminSeeding.AdminUserName));
        using var browser = host.CreateBrowser();
        using var otherBrowser = host.CreateBrowser();
        var fields = await browser.GetHiddenFieldsAsync(AntiforgeryTestPage.Path);
        Assert.True(browser.HasSessionCookie);
        if (!isSessionValid)
        {
            // Ends the session of the open page, whose form signs out.
            await host.SetPasswordAsync(AdminSeeding.AdminUserName, AccountTestForms.Password);
        }

        // Act
        var signOut = await SignOutAsync(browser, fields);
        var page = await browser.GetStringAsync(IdentityTestPage.Path);
        var otherPage = await otherBrowser.GetStringAsync(IdentityTestPage.Path);

        // Assert
        Assert.Contains(SignedOut, page, StringComparison.Ordinal);
        Assert.Contains(SignedInAsAdmin, otherPage, StringComparison.Ordinal);
        var cookie = Assert.Single(signOut.Headers.GetValues("Set-Cookie"), value => value.StartsWith("HomeBlaze.SignedOut=", StringComparison.Ordinal));
        Assert.Contains("; samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("; httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("expires", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("max-age", cookie, StringComparison.OrdinalIgnoreCase);
    }

    private static Dictionary<string, string> CreateSettings(string userName) => new() { ["AutoSignIn"] = userName };

    // Starts the host with the setting naming a reader, who need not change their password.
    private static async Task<AuthenticationTestHost> StartWithPersonAsync(string userName)
    {
        var host = await AuthenticationTestHost.StartAsync(settings: CreateSettings(userName));
        using var browser = await host.AddSignedInPersonAsync(userName, BuiltInRoles.ReaderName);
        return host;
    }

    // Gives the user an initial password that expires at the given time, as adding or resetting them does.
    private static async Task SetInitialPasswordExpiryAsync(AuthenticationTestHost host, string userName, DateTimeOffset expiry)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = (await userManager.FindByNameAsync(userName))!;
        user.InitialPasswordExpiry = expiry;
        Assert.True((await userManager.UpdateAsync(user)).Succeeded);
        await host.UserStore.RefreshUserAsync(user.Id, CancellationToken.None);
    }

    private static async Task<HttpResponseMessage> SignOutAsync(TestBrowser browser, Dictionary<string, string> fields)
    {
        var response = await browser.PostAsync(AccountEndpoints.LogoutPath, fields);
        Assert.Equal("/", TestBrowser.GetRedirectPath(response));
        return response;
    }
}
