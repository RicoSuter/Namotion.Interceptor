using System.Net;
using HomeBlaze.Authentication.Components.Accounts;
using HomeBlaze.Authentication.Components.Tests;
using HomeBlaze.Authorization;
using Microsoft.Extensions.Time.Testing;
using Xunit;
using static HomeBlaze.Authentication.Components.Tests.AccountTestForms;

namespace HomeBlaze.Authentication.Components.Tests.Accounts;

public class PasswordEndpointTests
{
    private const string AnotherPassword = "another good password";

    [Fact]
    public async Task WhenTheSeededAdminSetsAPassword_ThenTheSessionIsRefreshedAndAnEmptyPasswordIsRefusedAfterwards()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartUnclaimedAsync();
        using var browser = host.CreateBrowser();
        await SignInAsync(browser, AdminSeeding.AdminUserName, string.Empty);

        // Act
        var response = await SetPasswordAsync(browser, Password);

        // Assert
        Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(response));
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/protected")).StatusCode);
        Assert.False(host.GetUser(AdminSeeding.AdminUserName).MustChangePassword);

        using var emptyPasswordBrowser = host.CreateBrowser();
        Assert.Equal([InvalidSignIn], await TestBrowser.GetAccountErrorsAsync(await SignInAsync(emptyPasswordBrowser, AdminSeeding.AdminUserName, string.Empty)));
        Assert.False(emptyPasswordBrowser.HasSessionCookie);

        using var passwordBrowser = host.CreateBrowser();
        Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(await SignInAsync(passwordBrowser, AdminSeeding.AdminUserName, Password)));
        Assert.True(passwordBrowser.HasSessionCookie);
    }

    [Theory]
    [InlineData("/pages/a?tab=1", "/pages/a?tab=1")]
    [InlineData("https://evil.example/", "/")]
    public async Task WhenThePasswordIsChanged_ThenOnlyALocalReturnUrlIsFollowed(string returnUrl, string expected)
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        using var browser = host.CreateBrowser();
        await host.SignInWithPasswordAsync(browser, AdminSeeding.AdminUserName, Password);

        // Act
        var response = await browser.PostAccountFormAsync(AccountEndpoints.PasswordPath, new Dictionary<string, string>
        {
            ["currentPassword"] = Password,
            ["newPassword"] = AnotherPassword,
            ["confirmPassword"] = AnotherPassword,
            ["returnUrl"] = returnUrl
        });

        // Assert
        Assert.Equal(expected, await TestBrowser.GetAccountRedirectAsync(response));
    }

    [Fact]
    public async Task WhenThePasswordIsChanged_ThenTheOldPasswordAndTheOtherSessionsAreRefused()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        using var browser = host.CreateBrowser();
        await host.SignInWithPasswordAsync(browser, AdminSeeding.AdminUserName, Password);
        using var otherBrowser = host.CreateBrowser();
        await SignInAsync(otherBrowser, AdminSeeding.AdminUserName, Password);

        // Act
        var response = await SetPasswordAsync(browser, AnotherPassword, currentPassword: Password);

        // Assert
        Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(response));
        Assert.True(browser.HasSessionCookie);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/protected")).StatusCode);

        // The user store holds the new stamp, so the old session is refused before the endpoint.
        Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(
            await SetPasswordAsync(otherBrowser, "a password of the attacker", currentPassword: AnotherPassword), HttpStatusCode.Unauthorized));

        using var oldPasswordBrowser = host.CreateBrowser();
        Assert.Equal([InvalidSignIn], await TestBrowser.GetAccountErrorsAsync(await SignInAsync(oldPasswordBrowser, AdminSeeding.AdminUserName, Password)));
        using var newPasswordBrowser = host.CreateBrowser();
        Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(await SignInAsync(newPasswordBrowser, AdminSeeding.AdminUserName, AnotherPassword)));
    }

    [Fact]
    public async Task WhenTheNewPasswordsDiffer_ThenTheyAreRefusedWithAMessage()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartUnclaimedAsync();
        using var browser = host.CreateBrowser();
        await SignInAsync(browser, AdminSeeding.AdminUserName, string.Empty);

        // Act
        var response = await SetPasswordAsync(browser, Password, confirmPassword: "something else");

        // Assert
        Assert.Equal(["The new passwords do not match."], await TestBrowser.GetAccountErrorsAsync(response));
        Assert.True(host.GetUser(AdminSeeding.AdminUserName).MustChangePassword);
    }

    [Fact]
    public async Task WhenTheNewPasswordIsTooShort_ThenThePolicyErrorIsShownAndNothingIsStored()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartUnclaimedAsync();
        using var browser = host.CreateBrowser();
        await SignInAsync(browser, AdminSeeding.AdminUserName, string.Empty);

        // Act
        var response = await SetPasswordAsync(browser, "short");

        // Assert
        var error = Assert.Single(await TestBrowser.GetAccountErrorsAsync(response));
        Assert.Contains("10", error, StringComparison.Ordinal);
        Assert.Null((await FindStoredUserAsync(host, AdminSeeding.AdminUserName)).PasswordHash);
    }

    [Fact]
    public async Task WhenTheCurrentPasswordIsWrongFiveTimes_ThenTheUserIsLockedOutAndTheSessionKept()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        using var browser = host.CreateBrowser();
        await host.SignInWithPasswordAsync(browser, AdminSeeding.AdminUserName, Password);
        for (var attempt = 0; attempt < 4; attempt++)
        {
            Assert.Equal(["Incorrect password."], await TestBrowser.GetAccountErrorsAsync(await SetPasswordAsync(browser, AnotherPassword, currentPassword: "wrong password")));
        }

        // Act
        var lockedOut = await SetPasswordAsync(browser, AnotherPassword, currentPassword: "wrong password");
        var afterLockout = await SetPasswordAsync(browser, AnotherPassword, currentPassword: Password);

        // Assert
        Assert.Equal([PasswordChange.LockedOutError], await TestBrowser.GetAccountErrorsAsync(lockedOut));
        Assert.Equal([PasswordChange.LockedOutError], await TestBrowser.GetAccountErrorsAsync(afterLockout));
        Assert.NotNull(host.GetUser(AdminSeeding.AdminUserName).SignInLockedOutUntil);
        Assert.True(browser.HasSessionCookie);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync(BannersTestPage.Path)).StatusCode);
    }

    [Theory]
    [InlineData(4, "a typo")] // the wrong current password starts the lockout
    [InlineData(5, Password)]
    public async Task WhenFailedSignInsElsewhereLockTheUserOut_ThenChangingThePasswordIsRefusedAndTheSessionKept(int failedSignIns, string currentPassword)
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        using var browser = host.CreateBrowser();
        await host.SignInWithPasswordAsync(browser, AdminSeeding.AdminUserName, Password);
        using var attacker = host.CreateBrowser();
        for (var attempt = 0; attempt < failedSignIns; attempt++)
        {
            await SignInAsync(attacker, AdminSeeding.AdminUserName, "wrong password");
        }

        // Act
        var response = await SetPasswordAsync(browser, AnotherPassword, currentPassword: currentPassword);

        // Assert
        Assert.Equal([PasswordChange.LockedOutError], await TestBrowser.GetAccountErrorsAsync(response));
        Assert.NotNull(host.GetUser(AdminSeeding.AdminUserName).SignInLockedOutUntil);
        Assert.True(browser.HasSessionCookie);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync(BannersTestPage.Path)).StatusCode);
    }

    [Fact]
    public async Task WhenWrongPasswordsArriveAtTheSameTimeWithACookiePastTheStampInterval_ThenAllCountAndTheUserIsLockedOut()
    {
        // Arrange
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var host = await AuthenticationTestHost.StartAsync(time);
        using var browser = host.CreateBrowser();
        await host.SignInWithPasswordAsync(browser, AdminSeeding.AdminUserName, Password);
        // The stamp check of each request then loads the user before the password is verified.
        time.Advance(TimeSpan.FromMinutes(6));

        // Act
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ =>
            Task.Run(() => SetPasswordAsync(browser, AnotherPassword, currentPassword: "wrong password"))));
        var refused = await SetPasswordAsync(browser, AnotherPassword, currentPassword: Password);

        // Assert
        Assert.Equal(["Too many wrong passwords. Try again in a few minutes."], await TestBrowser.GetAccountErrorsAsync(refused));
    }

    [Fact]
    public async Task WhenWrongPasswordsArriveAtTheSameTimeInSignInsAndPasswordChanges_ThenAllCountAndTheUserIsLockedOut()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        using var first = host.CreateBrowser();
        using var second = host.CreateBrowser();
        await host.SignInWithPasswordAsync(first, AdminSeeding.AdminUserName, Password);
        await SignInAsync(second, AdminSeeding.AdminUserName, Password);

        // Act
        await Task.WhenAll(
            Task.Run(() => SetPasswordAsync(first, AnotherPassword, currentPassword: "wrong password")),
            Task.Run(() => SetPasswordAsync(second, AnotherPassword, currentPassword: "wrong password")),
            Task.Run(FailToSignInAsync),
            Task.Run(FailToSignInAsync),
            Task.Run(FailToSignInAsync));

        // Assert
        Assert.NotNull(host.GetUser(AdminSeeding.AdminUserName).SignInLockedOutUntil);

        async Task FailToSignInAsync()
        {
            using var attacker = host.CreateBrowser();
            await SignInAsync(attacker, AdminSeeding.AdminUserName, "wrong password");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAPersonWhoMustChangeThePasswordIsLockedOutByOthers_ThenTheyCanStillSetIt(bool hasInitialPassword)
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        using var browser = host.CreateBrowser();
        var userName = await SignInToSetPasswordAsync(host, browser, hasInitialPassword);
        await host.LockOutAsync(userName);

        // Act
        var response = await SetPasswordAsync(browser, Password);

        // Assert
        Assert.NotNull(host.GetUser(userName).SignInLockedOutUntil);
        Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(response));
        Assert.True(browser.HasSessionCookie);
        Assert.False(host.GetUser(userName).MustChangePassword);
    }

    [Fact]
    public async Task WhenThePasswordIsResetWhileSignedIn_ThenTheOldSessionCannotSetAPassword()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        using var browser = await host.AddSignedInPersonAsync("kid", BuiltInRoles.ReaderName);
        var reset = await host.AdministrationAsAdmin.ResetPasswordAsync("kid", CancellationToken.None);
        Assert.True(reset.Succeeded, reset.Error);

        // Act
        var response = await SetPasswordAsync(browser, "a password of the attacker");

        // Assert
        Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(response, HttpStatusCode.Unauthorized));
        using var newBrowser = host.CreateBrowser();
        Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(await SignInAsync(newBrowser, "kid", reset.InitialPassword!)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTheSaveOfARequiredPasswordFails_ThenNothingIsStoredAndTheSessionCanSetItAgain(bool hasInitialPassword)
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        using var browser = host.CreateBrowser();
        var userName = await SignInToSetPasswordAsync(host, browser, hasInitialPassword);
        var before = await FindStoredUserAsync(host, userName);
        host.FailingUserValidator.IsRefusing = true;
        var refused = await SetPasswordAsync(browser, Password);
        var afterRefusal = await FindStoredUserAsync(host, userName);
        var mustChangeAfterRefusal = host.GetUser(userName).MustChangePassword;
        host.FailingUserValidator.IsRefusing = false;

        // Act
        var response = await SetPasswordAsync(browser, Password);

        // Assert
        Assert.Equal([FailingUserValidator.Error], await TestBrowser.GetAccountErrorsAsync(refused));
        Assert.Equal(
            (before.PasswordHash, before.SecurityStamp, before.AllowsEmptyPassword, before.InitialPasswordExpiry),
            (afterRefusal.PasswordHash, afterRefusal.SecurityStamp, afterRefusal.AllowsEmptyPassword, afterRefusal.InitialPasswordExpiry));
        Assert.True(mustChangeAfterRefusal);
        Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(response));
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/protected")).StatusCode);
    }

    [Fact]
    public async Task WhenAUserWithoutAPasswordIsLockedByAnAdministrator_ThenTheyCannotSetAPassword()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartUnclaimedAsync();
        using var browser = host.CreateBrowser();
        await SignInAsync(browser, AdminSeeding.AdminUserName, string.Empty);
        // Directly in the database, as a lock that the stamp check alone would not notice.
        await host.LockOutAsync(AdminSeeding.AdminUserName, DateTimeOffset.MaxValue);

        // Act
        var response = await SetPasswordAsync(browser, Password);

        // Assert
        Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(response));
        Assert.False(browser.HasSessionCookie);
        Assert.Null((await FindStoredUserAsync(host, AdminSeeding.AdminUserName)).PasswordHash);
    }

    // Signs in the seeded admin with the empty password, or an added user with their initial password, and returns the name.
    private static async Task<string> SignInToSetPasswordAsync(AuthenticationTestHost host, TestBrowser browser, bool hasInitialPassword)
    {
        var (userName, password) = (AdminSeeding.AdminUserName, string.Empty);
        if (hasInitialPassword)
        {
            var added = await host.AdministrationAsAdmin.AddUserAsync("mom", null, [BuiltInRoles.ReaderName], CancellationToken.None);
            Assert.True(added.Succeeded, added.Error);
            (userName, password) = ("mom", added.InitialPassword!);
        }
        else
        {
            await host.SetAdministratorClaimedAsync(false);
        }

        Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(await SignInAsync(browser, userName, password)));
        return userName;
    }
}
