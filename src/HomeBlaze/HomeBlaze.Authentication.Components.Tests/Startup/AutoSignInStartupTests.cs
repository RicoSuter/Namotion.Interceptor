using System.Net;
using HomeBlaze.Authentication.Components.Tests.Middleware;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Testing;
using Xunit;

namespace HomeBlaze.Authentication.Components.Tests.Startup;

/// <summary>What the setting <c>Authentication:AutoSignIn</c> does with the empty password of the seeded or reset <c>admin</c>.</summary>
public sealed class AutoSignInStartupTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("homeblaze-authentication-");

    public void Dispose() => _directory.Delete(recursive: true);

    [Fact]
    public async Task WhenHomeBlazeStartsWithoutUsers_ThenAdminHasAnUnknownPasswordAndTheFirstPageShowsTheApp()
    {
        // Arrange
        var logger = new RecordingLogger();

        // Act
        await using var host = await AuthenticationTestHost.StartUnclaimedAsync(CreateSettings(AdminSeeding.AdminUserName), logger);

        // Assert
        using var browser = host.CreateBrowser();
        Assert.Contains("[admin||True]", await browser.GetStringAsync(IdentityTestPage.Path), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/protected")).StatusCode);
        var admin = await AccountTestForms.FindStoredUserAsync(host, AdminSeeding.AdminUserName);
        Assert.NotNull(admin.PasswordHash);
        Assert.False(admin.MustChangePassword);
        Assert.False(host.UserStore.IsSeededAdministratorUnclaimed);
        var warning = Assert.Single(logger.Warnings, message => message.Contains("admin", StringComparison.Ordinal));
        Assert.Contains("signed in as admin", warning, StringComparison.Ordinal);
        Assert.Contains("only for test instances", warning, StringComparison.Ordinal);
        Assert.Single(logger.Entries, IsReplacedPasswordEntry);

        using var otherBrowser = host.CreateBrowser(host: "homeblaze.example");
        var signIn = await AccountTestForms.SignInAsync(otherBrowser, AdminSeeding.AdminUserName, string.Empty);
        Assert.Equal([AccountTestForms.InvalidSignIn], await TestBrowser.GetAccountErrorsAsync(signIn));
    }

    [Fact]
    public async Task WhenAdminHasAPassword_ThenItIsKept()
    {
        // Arrange
        string? passwordHash;
        string? securityStamp;
        await using (var firstHost = await AuthenticationTestHost.StartUnclaimedAsync(CreateSettings()))
        {
            await firstHost.SetPasswordAsync(AdminSeeding.AdminUserName, AccountTestForms.Password);
            var stored = await AccountTestForms.FindStoredUserAsync(firstHost, AdminSeeding.AdminUserName);
            (passwordHash, securityStamp) = (stored.PasswordHash, stored.SecurityStamp);
        }

        var logger = new RecordingLogger();

        // Act
        await using var host = await AuthenticationTestHost.StartUnclaimedAsync(CreateSettings(AdminSeeding.AdminUserName), logger);

        // Assert
        Assert.DoesNotContain(logger.Entries, IsReplacedPasswordEntry);
        var admin = await AccountTestForms.FindStoredUserAsync(host, AdminSeeding.AdminUserName);
        Assert.Equal((passwordHash, securityStamp), (admin.PasswordHash, admin.SecurityStamp));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("kid")]
    public async Task WhenTheSettingDoesNotNameAdmin_ThenAdminKeepsTheEmptyPassword(string? userName)
    {
        // Arrange & Act
        await using var host = await AuthenticationTestHost.StartUnclaimedAsync(CreateSettings(userName));

        // Assert
        Assert.True(host.UserStore.IsSeededAdministratorUnclaimed);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(AdminSeeding.AdminUserName, false)]
    public async Task WhenAdminIsResetAfterAnAutomaticSignIn_ThenOnlyAStartWithoutTheSettingAsksForAPassword(string? userName, bool expected)
    {
        // Arrange
        await using (var firstHost = await AuthenticationTestHost.StartUnclaimedAsync(CreateSettings(AdminSeeding.AdminUserName)))
        {
            Assert.True(await firstHost.Services.ResetAdminAsync());
        }

        // Act
        await using var host = await AuthenticationTestHost.StartUnclaimedAsync(CreateSettings(userName));

        // Assert
        Assert.Equal(expected, host.UserStore.IsSeededAdministratorUnclaimed);
    }

    private static bool IsReplacedPasswordEntry((LogLevel Level, string Message, Exception? Exception) entry) =>
        entry.Message.Contains("replaced the empty password of admin", StringComparison.Ordinal) &&
        entry.Message.Contains("--reset-admin", StringComparison.Ordinal);

    // The settings of a database that a later start opens again.
    private Dictionary<string, string> CreateSettings(string? userName = null)
    {
        var settings = new Dictionary<string, string> { [nameof(AuthenticationOptions.Database)] = Path.Combine(_directory.FullName, "authentication.db") };
        if (userName is not null)
        {
            settings["AutoSignIn"] = userName;
        }

        return settings;
    }
}
