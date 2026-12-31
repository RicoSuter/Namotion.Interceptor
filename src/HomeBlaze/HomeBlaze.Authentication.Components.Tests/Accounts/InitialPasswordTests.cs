using System.Net;
using HomeBlaze.Authentication.Components.Accounts;
using HomeBlaze.Authorization;
using Microsoft.Extensions.Time.Testing;
using Namotion.Interceptor.Testing;
using Xunit;
using static HomeBlaze.Authentication.Components.Tests.AccountTestForms;

namespace HomeBlaze.Authentication.Components.Tests.Accounts;

public class InitialPasswordTests
{
    [Fact]
    public async Task WhenAnAddedUserSignsInWithTheInitialPassword_ThenTheyAreSignedInAndMustChangeIt()
    {
        // Arrange
        var logger = new RecordingLogger();
        await using var host = await AuthenticationTestHost.StartAsync(logger: logger);
        var added = await host.AdministrationAsAdmin.AddUserAsync("mom", null, [BuiltInRoles.ReaderName], CancellationToken.None);
        Assert.True(added.Succeeded, added.Error);
        using var browser = host.CreateBrowser();

        // Act
        var response = await SignInAsync(browser, "mom", added.InitialPassword!, "/protected?tab=1");

        // Assert
        Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(response));
        Assert.True(browser.HasSessionCookie);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync("/protected")).StatusCode);
        Assert.True(host.GetUser("mom").MustChangePassword);
        Assert.NotNull(host.GetUser("mom").LastLogin);
        Assert.DoesNotContain(logger.Entries, entry => entry.Message.Contains(added.InitialPassword!, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task WhenTheInitialPasswordIsReplaced_ThenTheNewPasswordSignsInAndTheInitialOneIsRefused()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        var added = await host.AdministrationAsAdmin.AddUserAsync("mom", null, [BuiltInRoles.ReaderName], CancellationToken.None);
        Assert.True(added.Succeeded, added.Error);
        using var browser = host.CreateBrowser();
        Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(await SignInAsync(browser, "mom", added.InitialPassword!)));

        // Act
        var response = await SetPasswordAsync(browser, Password);

        // Assert
        Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(response));
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/protected")).StatusCode);
        Assert.False(host.GetUser("mom").MustChangePassword);
        Assert.Null((await FindStoredUserAsync(host, "mom")).InitialPasswordExpiry);

        using var signInBrowser = host.CreateBrowser();
        Assert.Equal("/pages/a", await TestBrowser.GetAccountRedirectAsync(await SignInAsync(signInBrowser, "mom", Password, "/pages/a")));

        using var initialBrowser = host.CreateBrowser();
        Assert.Equal([InvalidSignIn], await TestBrowser.GetAccountErrorsAsync(await SignInAsync(initialBrowser, "mom", added.InitialPassword!)));
        Assert.False(initialBrowser.HasSessionCookie);
    }

    [Fact]
    public async Task WhenTheInitialPasswordIsChosenAsTheNewOne_ThenItIsRefusedAndThePersonStillMustChangeIt()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        var added = await host.AdministrationAsAdmin.AddUserAsync("mom", null, [BuiltInRoles.ReaderName], CancellationToken.None);
        Assert.True(added.Succeeded, added.Error);
        using var browser = host.CreateBrowser();
        Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(await SignInAsync(browser, "mom", added.InitialPassword!)));

        // Act
        var response = await SetPasswordAsync(browser, added.InitialPassword!);

        // Assert
        Assert.Equal([PasswordChange.InitialPasswordReusedError], await TestBrowser.GetAccountErrorsAsync(response));
        Assert.True(host.GetUser("mom").MustChangePassword);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync("/protected")).StatusCode);
    }

    [Fact]
    public async Task WhenAPersonKeepsSignedInWithTheInitialPassword_ThenTheSessionEndsWithTheBrowser()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        var added = await host.AdministrationAsAdmin.AddUserAsync("mom", null, [BuiltInRoles.ReaderName], CancellationToken.None);
        Assert.True(added.Succeeded, added.Error);
        Assert.True((await host.AdministrationAsAdmin.AddUserAsync("kid", null, [BuiltInRoles.ReaderName], CancellationToken.None)).Succeeded);
        await host.SetPasswordAsync("kid", Password);
        using var initialBrowser = host.CreateBrowser();
        using var ownBrowser = host.CreateBrowser();

        // Act
        var initial = await SignInAsync(initialBrowser, "mom", added.InitialPassword!, rememberMe: true);
        var own = await SignInAsync(ownBrowser, "kid", Password, rememberMe: true);

        // Assert
        Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(initial));
        Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(own));
        Assert.False(initialBrowser.IsSessionCookiePersistent);
        Assert.True(ownBrowser.IsSessionCookiePersistent);
    }

    [Fact]
    public async Task WhenTheInitialPasswordExpired_ThenTheRightOneIsRefusedAsExpiredAndResetsTheFailedAccesses()
    {
        // Arrange
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var host = await AuthenticationTestHost.StartAsync(time);
        var added = await host.AdministrationAsAdmin.AddUserAsync("mom", null, [BuiltInRoles.ReaderName], CancellationToken.None);
        Assert.True(added.Succeeded, added.Error);
        using var browser = host.CreateBrowser();
        Assert.Equal([InvalidSignIn], await TestBrowser.GetAccountErrorsAsync(await SignInAsync(browser, "mom", "a wrong password")));
        var failedAccessesBefore = (await FindStoredUserAsync(host, "mom")).AccessFailedCount;
        time.Advance(UserChangeResult.InitialPasswordLifetime + TimeSpan.FromMinutes(1));

        // Act
        var expired = await SignInAsync(browser, "mom", added.InitialPassword!);
        var failedAccessesAfterExpired = (await FindStoredUserAsync(host, "mom")).AccessFailedCount;
        var wrong = await SignInAsync(browser, "mom", "a wrong password");

        // Assert
        Assert.Equal(1, failedAccessesBefore);
        Assert.Equal([InitialPasswordExpired], await TestBrowser.GetAccountErrorsAsync(expired));
        Assert.Equal(0, failedAccessesAfterExpired);
        Assert.Equal([InvalidSignIn], await TestBrowser.GetAccountErrorsAsync(wrong));
        Assert.Equal(1, (await FindStoredUserAsync(host, "mom")).AccessFailedCount);
        Assert.False(browser.HasSessionCookie);
    }

    [Fact]
    public async Task WhenTheInitialPasswordExpiresAfterSigningIn_ThenTheSessionCannotReplaceIt()
    {
        // Arrange
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var host = await AuthenticationTestHost.StartAsync(time);
        var added = await host.AdministrationAsAdmin.AddUserAsync("mom", null, [BuiltInRoles.ReaderName], CancellationToken.None);
        Assert.True(added.Succeeded, added.Error);
        using var browser = host.CreateBrowser();
        Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(await SignInAsync(browser, "mom", added.InitialPassword!)));
        time.Advance(UserChangeResult.InitialPasswordLifetime + TimeSpan.FromMinutes(1));

        // Act
        var response = await SetPasswordAsync(browser, Password);

        // Assert
        Assert.Equal([InitialPasswordExpired], await TestBrowser.GetAccountErrorsAsync(response));
        Assert.True(host.GetUser("mom").MustChangePassword);
    }
}
