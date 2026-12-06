using System.Net;
using HomeBlaze.Authorization;
using Namotion.Interceptor.Testing;
using Xunit;
using static HomeBlaze.Authentication.Blazor.Tests.AccountTestForms;

namespace HomeBlaze.Authentication.Blazor.Tests;

public class DisplayNameEndpointTests
{
    [Fact]
    public async Task WhenASignedInPersonSetsTheirDisplayName_ThenItIsStoredLoggedAndTheSessionStays()
    {
        // Arrange
        var logger = new RecordingLogger();
        await using var host = await AuthenticationTestHost.StartAsync(logger: logger);
        await host.SetPasswordAsync(AdminSeeding.AdminUserName, Password);
        using var browser = host.CreateBrowser();
        await SignInAsync(browser, AdminSeeding.AdminUserName, Password);

        // Act
        var response = await SetDisplayNameAsync(browser, " Rémi Admin ", "/pages/a");

        // Assert
        Assert.Equal("/pages/a", await TestBrowser.GetAccountRedirectAsync(response));
        Assert.Equal("Rémi Admin", host.GetUser(AdminSeeding.AdminUserName).DisplayName);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/protected")).StatusCode);
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("display name", StringComparison.Ordinal) && entry.Message.Contains(AdminSeeding.AdminUserName, StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenTheDisplayNameIsInvalid_ThenTheErrorIsAnsweredAndNothingIsStored()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        await host.SetPasswordAsync(AdminSeeding.AdminUserName, Password);
        using var browser = host.CreateBrowser();
        await SignInAsync(browser, AdminSeeding.AdminUserName, Password);

        // Act
        var response = await SetDisplayNameAsync(browser, "Admin‮");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["The display name contains a control, invisible, private use or unassigned character."], await TestBrowser.GetAccountErrorsAsync(response));
        Assert.Null(host.GetUser(AdminSeeding.AdminUserName).DisplayName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTheSessionWasEndedByAResetOrALock_ThenItCannotSetTheDisplayName(bool isLock)
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        using var browser = await host.AddSignedInPersonAsync("kid", BuiltInRoles.ReaderName);
        var ended = isLock
            ? await host.AdministrationAsAdmin.SetLockedAsync("kid", true, CancellationToken.None)
            : await host.AdministrationAsAdmin.ResetPasswordAsync("kid", CancellationToken.None);
        Assert.True(ended.Succeeded, ended.Error);

        // Act
        var response = await SetDisplayNameAsync(browser, "Kid");

        // Assert
        // The cookie is refused before the endpoint and kept, as every request refuses it.
        Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(response, HttpStatusCode.Unauthorized));
        Assert.True(browser.HasSessionCookie);
        Assert.Null(host.UserStore.GetDisplayName(host.UserStore.GetUserId("kid")!));
    }

}
