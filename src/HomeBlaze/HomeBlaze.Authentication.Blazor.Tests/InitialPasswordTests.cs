using System.Net;
using HomeBlaze.Authentication.Data;
using HomeBlaze.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Namotion.Interceptor.Testing;
using Xunit;
using static HomeBlaze.Authentication.Blazor.Tests.AccountTestForms;

namespace HomeBlaze.Authentication.Blazor.Tests;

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
        Assert.Null((await FindUserAsync(host, "mom")).InitialPasswordExpiry);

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
        Assert.Equal(["Choose a password other than the initial password."], await TestBrowser.GetAccountErrorsAsync(response));
        Assert.True(host.GetUser("mom").MustChangePassword);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync("/protected")).StatusCode);
    }

    [Fact]
    public async Task WhenStoringTheNewPasswordFails_ThenTheInitialPasswordStaysAndTheSessionCanSetItAgain()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        var added = await host.AdministrationAsAdmin.AddUserAsync("mom", null, [BuiltInRoles.ReaderName], CancellationToken.None);
        Assert.True(added.Succeeded, added.Error);
        using var browser = host.CreateBrowser();
        Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(await SignInAsync(browser, "mom", added.InitialPassword!)));
        host.FailingUserValidator.IsRefusing = true;
        var refused = await SetPasswordAsync(browser, Password);
        host.FailingUserValidator.IsRefusing = false;

        // Act
        var response = await SetPasswordAsync(browser, Password);

        // Assert
        Assert.Single(await TestBrowser.GetAccountErrorsAsync(refused));
        Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(response));
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/protected")).StatusCode);
    }

    [Fact]
    public async Task WhenTheInitialPasswordExpired_ThenItIsRefusedAsExpiredWithoutCountingAFailedAccess()
    {
        // Arrange
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var host = await AuthenticationTestHost.StartAsync(time);
        var added = await host.AdministrationAsAdmin.AddUserAsync("mom", null, [BuiltInRoles.ReaderName], CancellationToken.None);
        Assert.True(added.Succeeded, added.Error);
        time.Advance(UserChangeResult.InitialPasswordLifetime + TimeSpan.FromMinutes(1));
        using var browser = host.CreateBrowser();

        // Act
        var expired = await SignInAsync(browser, "mom", added.InitialPassword!);
        var failedAccessCount = (await FindUserAsync(host, "mom")).AccessFailedCount;
        var wrong = await SignInAsync(browser, "mom", "a wrong password");

        // Assert
        Assert.Equal([InitialPasswordExpired], await TestBrowser.GetAccountErrorsAsync(expired));
        Assert.Equal(0, failedAccessCount);
        Assert.Equal([InvalidSignIn], await TestBrowser.GetAccountErrorsAsync(wrong));
        Assert.Equal(1, (await FindUserAsync(host, "mom")).AccessFailedCount);
        Assert.False(browser.HasSessionCookie);
    }

    [Fact]
    public async Task WhenTheInitialPasswordIsUsedBeforeItExpires_ThenItSignsIn()
    {
        // Arrange
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var host = await AuthenticationTestHost.StartAsync(time);
        var added = await host.AdministrationAsAdmin.AddUserAsync("mom", null, [BuiltInRoles.ReaderName], CancellationToken.None);
        Assert.True(added.Succeeded, added.Error);
        time.Advance(UserChangeResult.InitialPasswordLifetime - TimeSpan.FromMinutes(1));
        using var browser = host.CreateBrowser();

        // Act
        var response = await SignInAsync(browser, "mom", added.InitialPassword!);

        // Assert
        Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(response));
        Assert.True(browser.HasSessionCookie);
    }

    [Fact]
    public async Task WhenAPasswordIsReset_ThenTheSessionsEndAndOnlyTheNewInitialPasswordSignsIn()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        var added = await host.AdministrationAsAdmin.AddUserAsync("kid", null, [BuiltInRoles.ReaderName], CancellationToken.None);
        Assert.True(added.Succeeded, added.Error);
        await host.SetPasswordAsync("kid", Password);
        using var oldBrowser = host.CreateBrowser();
        Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(await SignInAsync(oldBrowser, "kid", Password)));

        // Act
        var reset = await host.AdministrationAsAdmin.ResetPasswordAsync("kid", CancellationToken.None);

        // Assert
        Assert.True(reset.Succeeded, reset.Error);
        Assert.NotEqual(added.InitialPassword, reset.InitialPassword);
        Assert.True(host.GetUser("kid").MustChangePassword);
        Assert.Equal(HttpStatusCode.Redirect, (await oldBrowser.GetAsync("/protected")).StatusCode);
        using var browser = host.CreateBrowser();
        Assert.Equal([InvalidSignIn], await TestBrowser.GetAccountErrorsAsync(await SignInAsync(browser, "kid", Password)));
        Assert.Equal([InvalidSignIn], await TestBrowser.GetAccountErrorsAsync(await SignInAsync(browser, "kid", added.InitialPassword!)));
        Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(await SignInAsync(browser, "kid", reset.InitialPassword!)));
    }

    private static async Task<ApplicationUser> FindUserAsync(AuthenticationTestHost host, string userName)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        return (await userManager.FindByNameAsync(userName))!;
    }
}
