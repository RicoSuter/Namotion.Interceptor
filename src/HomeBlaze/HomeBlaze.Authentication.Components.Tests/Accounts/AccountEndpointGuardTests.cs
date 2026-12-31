using System.Net;
using Xunit;
using static HomeBlaze.Authentication.Components.Tests.AccountTestForms;

namespace HomeBlaze.Authentication.Components.Tests.Accounts;

/// <summary>The guards every account endpoint has: the antiforgery token, the session and the rate limit.</summary>
public class AccountEndpointGuardTests
{
    private const string AnotherPassword = "another correct horse";

    [Theory]
    [InlineData(AccountEndpoints.DisplayNamePath)]
    [InlineData(AccountEndpoints.PasswordPath)]
    [InlineData(AccountEndpoints.SignInPath)]
    [InlineData(AccountEndpoints.LogoutPath)]
    public async Task WhenAnAccountFormIsPostedWithoutTheAntiforgeryToken_ThenItIsRejectedAndNothingChanges(string path)
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        using var browser = host.CreateBrowser();
        var isSignedIn = path != AccountEndpoints.SignInPath;
        if (isSignedIn)
        {
            await host.SignInWithPasswordAsync(browser, AdminSeeding.AdminUserName, Password);
        }
        else
        {
            await host.SetPasswordAsync(AdminSeeding.AdminUserName, Password);
        }

        var before = await FindStoredUserAsync(host, AdminSeeding.AdminUserName);

        // Act
        // The logout is a plain form post, which the script of a dialog does not send.
        var response = path == AccountEndpoints.LogoutPath
            ? await browser.PostAsync(path, GetValidForm(path))
            : await browser.PostAccountFormAsync(path, GetValidForm(path), withToken: false);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertNothingChangedAsync(host, browser, before, isSignedIn);
    }

    [Theory]
    [InlineData(AccountEndpoints.DisplayNamePath)]
    [InlineData(AccountEndpoints.PasswordPath)]
    public async Task WhenNobodyIsSignedIn_ThenTheAccountEndpointAnswersUnauthorized(string path)
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        using var browser = host.CreateBrowser();

        // Act
        var response = await browser.PostAccountFormAsync(path, GetValidForm(path));

        // Assert
        Assert.Equal("/", await TestBrowser.GetAccountRedirectAsync(response, HttpStatusCode.Unauthorized));
        Assert.Null(host.GetUser(AdminSeeding.AdminUserName).DisplayName);
    }

    [Theory]
    [InlineData(AccountEndpoints.DisplayNamePath)]
    [InlineData(AccountEndpoints.PasswordPath)]
    [InlineData(AccountEndpoints.SignInPath)]
    public async Task WhenAnAccountEndpointIsPostedTooOften_ThenItIsRateLimited(string path)
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        using var browser = host.CreateBrowser();
        var isSignedIn = path != AccountEndpoints.SignInPath;
        // The sign-in is the first of the ten posts the limit allows.
        var permits = 10;
        if (isSignedIn)
        {
            await host.SignInWithPasswordAsync(browser, AdminSeeding.AdminUserName, Password);
            permits--;
        }
        else
        {
            await host.SetPasswordAsync(AdminSeeding.AdminUserName, Password);
        }

        var before = await FindStoredUserAsync(host, AdminSeeding.AdminUserName);
        for (var attempt = 0; attempt < permits; attempt++)
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAccountFormAsync(path, GetInvalidForm(path))).StatusCode);
        }

        // Act
        var limited = await browser.PostAccountFormAsync(path, GetValidForm(path));

        // Assert
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        await AssertNothingChangedAsync(host, browser, before, isSignedIn);
    }

    private static async Task AssertNothingChangedAsync(AuthenticationTestHost host, TestBrowser browser, Data.ApplicationUser before, bool isSignedIn)
    {
        var after = await FindStoredUserAsync(host, AdminSeeding.AdminUserName);
        Assert.Equal(before.PasswordHash, after.PasswordHash);
        Assert.Equal(before.SecurityStamp, after.SecurityStamp);
        Assert.Null(host.GetUser(AdminSeeding.AdminUserName).DisplayName);
        Assert.Equal(isSignedIn, browser.HasSessionCookie);
        if (isSignedIn)
        {
            Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/protected")).StatusCode);
        }
        else
        {
            Assert.Null(host.GetUser(AdminSeeding.AdminUserName).LastLogin);
        }
    }

    // The fields with which the endpoint would change something.
    private static Dictionary<string, string> GetValidForm(string path) => path switch
    {
        AccountEndpoints.DisplayNamePath => new() { ["displayName"] = "Admin" },
        AccountEndpoints.PasswordPath => new()
        {
            ["currentPassword"] = Password,
            ["newPassword"] = AnotherPassword,
            ["confirmPassword"] = AnotherPassword
        },
        AccountEndpoints.SignInPath => new() { ["userName"] = AdminSeeding.AdminUserName, ["password"] = Password },
        _ => []
    };

    // The fields that the endpoint refuses with 400 itself.
    private static Dictionary<string, string> GetInvalidForm(string path) => path switch
    {
        AccountEndpoints.DisplayNamePath => new() { ["displayName"] = "Admin\u0007" },
        AccountEndpoints.PasswordPath => new()
        {
            ["currentPassword"] = Password,
            ["newPassword"] = AnotherPassword,
            ["confirmPassword"] = "something else"
        },
        AccountEndpoints.SignInPath => new() { ["userName"] = "nobody", ["password"] = "wrong password" },
        _ => throw new ArgumentOutOfRangeException(nameof(path))
    };
}
