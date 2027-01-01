using HomeBlaze.Authentication;
using HomeBlaze.Authorization;
using HomeBlaze.E2E.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace HomeBlaze.E2E.Tests;

/// <summary>
/// E2E tests for signing in and out and managing the account in the dialogs of the app, on a server of their own whose
/// seeded administrator still has the empty password of seeding.
/// </summary>
[Collection(nameof(UnclaimedAdministratorCollection))]
[Trait("Category", "Integration")]
public class SignInTests
{
    private const string NewPassword = "e2e-new-password";
    private const string InvalidSignIn = "The user name or password is wrong, or the account is locked. Try again later.";

    private readonly UnclaimedAdministratorFixture _fixture;

    public SignInTests(UnclaimedAdministratorFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task WhenAVisitorWithoutRolesOpensAPage_ThenOnlyTheFrameAndTheSignInDialogShowAndSigningInStaysOnThePage()
    {
        // Arrange
        var userName = TestNames.Create("visitor");
        await using var person = await _fixture.AddPersonAsync(userName, BuiltInRoles.ReaderName);
        var page = await _fixture.CreatePageAsync();

        // Act
        await page.GotoAsync($"{_fixture.ServerAddress}pages/Demo/Controls.md");

        // Assert
        await Assertions.Expect(page.Locator("#sign-in-user-name")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("app-bar-brand")).ToHaveTextAsync("HomeBlaze");
        await Assertions.Expect(page.Locator("#nav-drawer")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
        await Assertions.Expect(page.GetByTestId("user-menu-sign-in")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
        // The test server is on a loopback address, where the warning of unencrypted HTTP does not show.
        await Assertions.Expect(page.GetByTestId("unencrypted-http-warning")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
        await Assertions.Expect(page.Locator(".mud-dialog .mud-button-close")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
        Assert.Equal("/pages/Demo/Controls.md", new Uri(page.Url).AbsolutePath);

        // Act
        await PlaywrightFixture.FillSignInDialogAsync(page, userName, PlaywrightFixture.Password);

        // Assert
        await AssertSignedInAsync(page, userName);
        Assert.Equal("/pages/Demo/Controls.md", new Uri(page.Url).AbsolutePath);
    }

    [Fact]
    public async Task WhenAWrongPasswordIsEntered_ThenTheDialogShowsTheRefusalAndClearsThePassword()
    {
        // Arrange
        var userName = TestNames.Create("mistyped");
        await using var person = await _fixture.AddPersonAsync(userName, BuiltInRoles.ReaderName);
        var page = await _fixture.CreatePageAsync();
        await page.GotoAsync(_fixture.ServerAddress);

        // Act
        await PlaywrightFixture.FillSignInDialogAsync(page, userName, "a wrong password");

        // Assert
        await Assertions.Expect(page.GetByTestId("account-form-errors")).ToHaveTextAsync(InvalidSignIn);
        await Assertions.Expect(page.Locator("#sign-in-password")).ToHaveValueAsync(string.Empty);
        await Assertions.Expect(page.Locator("#sign-in-user-name")).ToHaveValueAsync(userName);
        await Assertions.Expect(page.GetByTestId("user-menu")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
    }

    [Fact]
    public async Task WhenAnonymousHoldsReader_ThenTheAppShowsAndTheSignInDialogOfTheUserMenuSignsInOnTheSamePage()
    {
        // Arrange
        var userName = TestNames.Create("household");
        await using var person = await _fixture.AddPersonAsync(userName, BuiltInRoles.ReaderName);
        await SetAnonymousRolesAsync([BuiltInRoles.ReaderName]);
        try
        {
            var page = await _fixture.CreatePageAsync();
            await page.GotoAsync($"{_fixture.ServerAddress}pages/Demo/Controls.md");
            await page.WaitUntilInteractiveAsync();
            await Assertions.Expect(page.Locator("#nav-drawer")).ToHaveCountAsync(1);
            await Assertions.Expect(page.Locator(".mud-dialog")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });

            // Act
            await PlaywrightFixture.FillSignInDialogAsync(page, userName, PlaywrightFixture.Password);

            // Assert
            await AssertSignedInAsync(page, userName);
            Assert.Equal("/pages/Demo/Controls.md", new Uri(page.Url).AbsolutePath);
        }
        finally
        {
            await SetAnonymousRolesAsync([]);
        }
    }

    [Fact]
    public async Task WhenAVisitorGoesBackOnceAnonymousLostItsRoles_ThenTheSignInDialogStaysAndSignsIn()
    {
        // Arrange
        var userName = TestNames.Create("returning");
        await using var person = await _fixture.AddPersonAsync(userName, BuiltInRoles.ReaderName);
        await SetAnonymousRolesAsync([BuiltInRoles.ReaderName]);
        try
        {
            var page = await _fixture.CreatePageAsync();
            await page.GotoAsync($"{_fixture.ServerAddress}pages/Demo/Controls.md");
            await page.WaitUntilInteractiveAsync();
            await page.Locator("#nav-drawer a[href$='/Demo/Inline.md']").ClickAsync();
            await _fixture.WaitForUrlAsync(page, url => new Uri(url).AbsolutePath == "/pages/Demo/Inline.md");
            await SetAnonymousRolesAsync([]);
            await Assertions.Expect(page.Locator("#sign-in-user-name")).ToBeVisibleAsync();

            // Act
            await page.EvaluateAsync("() => history.back()");
            await _fixture.WaitForUrlAsync(page, url => new Uri(url).AbsolutePath == "/pages/Demo/Controls.md");

            // Assert
            await PlaywrightFixture.FillSignInDialogAsync(page, userName, PlaywrightFixture.Password);
            await AssertSignedInAsync(page, userName);
        }
        finally
        {
            await SetAnonymousRolesAsync([]);
        }
    }

    [Fact]
    public async Task WhenTheSeededAdministratorSignsInWithAnEmptyPassword_ThenTheySetAPasswordInADialogThatCannotBeClosed()
    {
        // Arrange
        var page = await _fixture.CreatePageAsync();
        try
        {
            // Act
            await _fixture.SignInAsync(page, AdminSeeding.AdminUserName, string.Empty);

            // Assert
            var dialog = page.GetByTestId("set-password-dialog");
            await Assertions.Expect(dialog).ToBeVisibleAsync();
            await Assertions.Expect(page.Locator("#set-password-current")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
            await Assertions.Expect(page.Locator(".mud-dialog .mud-button-close")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
            await Assertions.Expect(page.Locator("#nav-drawer")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
            await page.GetByRole(AriaRole.Dialog).WaitForDialogFocusAsync();
            await page.Locator("#set-password-new").FocusAsync();
            await page.Keyboard.PressAsync("Escape");
            await Assertions.Expect(dialog).ToBeVisibleAsync();

            // Act
            await SetPasswordAsync(page, "set-password");

            // Assert
            await AssertSignedInAsync(page, AdminSeeding.AdminUserName);
            Assert.False(_fixture.ServerServices.GetRequiredService<UserStore>().IsSeededAdministratorUnclaimed);
        }
        finally
        {
            await _fixture.RestoreUnclaimedAdministratorAsync();
        }
    }

    [Fact]
    public async Task WhenAnInitialPasswordIsCreatedWithTheAddUserOperation_ThenTheNewUserSignsInWithItAndSetsTheirOwn()
    {
        // Arrange
        var managerName = TestNames.Create("manager");
        var addedName = TestNames.Create("added");
        await using var manager = await _fixture.AddAdministratorAsync(managerName);
        try
        {
            var page = await _fixture.CreatePageAsync(SignedInAs.User(managerName));
            await page.GotoAsync($"{_fixture.ServerAddress}browser/Authorization");
            await page.WaitForFunctionAsync(SubjectBrowserPage.IsInteractive, null, new() { Timeout = AssertionTimeouts.Default });
            await Assertions.Expect(page.Locator("#scrollContainer [data-testid='subject-pane']")).ToHaveCountAsync(2);
            var dialog = await SubjectBrowserPage.OpenOperationDialogAsync(page.Locator("#scrollContainer [data-testid='subject-pane']").Last, "Add User");
            await dialog.Locator("input").First.FillAsync(addedName);
            await Assertions.Expect(dialog.Locator("textarea")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
            await SubjectBrowserPage.ExecuteAsync(dialog);
            var secret = page.GetByTestId("one-time-secret-value");
            await Assertions.Expect(secret).Not.ToBeEmptyAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Dialog).Filter(new() { Has = secret })).ToContainTextAsync($"Initial password for {addedName}");
            var initialPassword = (await secret.InnerTextAsync()).Trim();

            // Act
            var newUserPage = await _fixture.CreatePageAsync();
            await _fixture.SignInAsync(newUserPage, addedName, initialPassword);

            // Assert
            await Assertions.Expect(newUserPage.GetByTestId("set-password-dialog")).ToBeVisibleAsync();

            // Act
            await newUserPage.GetByRole(AriaRole.Dialog).WaitForDialogFocusAsync();
            await SetPasswordAsync(newUserPage, "set-password");

            // Assert
            await AssertSignedInAsync(newUserPage, addedName);
        }
        finally
        {
            var userStore = _fixture.ServerServices.GetRequiredService<UserStore>();
            if (userStore.GetUserId(addedName) is not null)
            {
                await _fixture.RemovePersonAsync(addedName);
            }
        }
    }

    [Fact]
    public async Task WhenAPersonChangesTheirPasswordInTheAccountDialog_ThenOnlyTheNewPasswordSignsThemIn()
    {
        // Arrange
        var userName = TestNames.Create("changing");
        await using var person = await _fixture.AddPersonAsync(userName, BuiltInRoles.ReaderName);
        var page = await _fixture.CreatePageAsync(SignedInAs.User(userName));
        await page.WaitUntilInteractiveAsync();
        await page.GetByTestId("user-menu").ClickAsync();
        await page.GetByTestId("user-menu-account").ClickAsync();
        var dialog = page.GetByTestId("account-dialog");
        await Assertions.Expect(dialog.GetByTestId("account-name")).ToHaveTextAsync(userName);
        await Assertions.Expect(dialog.GetByTestId("account-roles")).ToHaveTextAsync(BuiltInRoles.ReaderName);
        await Assertions.Expect(page.GetByTestId("unencrypted-http-warning")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
        await page.GetByRole(AriaRole.Dialog).WaitForDialogFocusAsync();

        // Act
        await page.Locator("#account-password-current").FillAsync(PlaywrightFixture.Password);
        await SetPasswordAsync(page, "account-password");

        // Assert
        await Assertions.Expect(dialog).ToHaveCountAsync(0);
        await AssertSignedInAsync(page, userName);

        var oldPasswordPage = await _fixture.CreatePageAsync();
        await oldPasswordPage.GotoAsync(_fixture.ServerAddress);
        await PlaywrightFixture.FillSignInDialogAsync(oldPasswordPage, userName, PlaywrightFixture.Password);
        await Assertions.Expect(oldPasswordPage.GetByTestId("account-form-errors")).ToHaveTextAsync(InvalidSignIn);

        var newPasswordPage = await _fixture.CreatePageAsync();
        await _fixture.SignInAsync(newPasswordPage, userName, NewPassword);
        await AssertSignedInAsync(newPasswordPage, userName);
    }

    [Fact]
    public async Task WhenAPersonOpensTheAccountDialogFromTheUserMenu_ThenTheDialogHasTheFocusAndEscapeReturnsItToTheMenu()
    {
        // Arrange
        var userName = TestNames.Create("focusing");
        await using var person = await _fixture.AddPersonAsync(userName, BuiltInRoles.ReaderName);
        var page = await _fixture.CreatePageAsync(SignedInAs.User(userName));
        await page.WaitUntilInteractiveAsync();
        var menuButton = page.GetByRole(AriaRole.Button, new() { Name = "Open the user menu" });
        await menuButton.ClickAsync();

        // Act
        await page.GetByTestId("user-menu-account").ClickAsync();

        // Assert
        var dialog = page.GetByRole(AriaRole.Dialog);
        await Assertions.Expect(dialog.GetByTestId("account-name")).ToHaveTextAsync(userName);
        await Assertions.Expect(dialog.Locator(":focus")).ToBeFocusedAsync();

        // Act
        await page.Keyboard.PressAsync("Escape");

        // Assert
        await Assertions.Expect(dialog).ToHaveCountAsync(0);
        await Assertions.Expect(menuButton).ToBeFocusedAsync();
    }

    [Fact]
    public async Task WhenAPersonSignsOutFromTheUserMenu_ThenTheyAreSignedOutAndSeeTheSignInDialog()
    {
        // Arrange
        var userName = TestNames.Create("leaving");
        await using var person = await _fixture.AddPersonAsync(userName, BuiltInRoles.ReaderName);
        var page = await _fixture.CreatePageAsync(SignedInAs.User(userName));
        await page.GotoAsync($"{_fixture.ServerAddress}pages/Demo/Controls.md");
        await page.WaitUntilInteractiveAsync();

        // Act: the form in the menu posts the antiforgery token of the prerendered page.
        await page.GetByTestId("user-menu").ClickAsync();
        await page.Locator(".mud-popover-open").GetByRole(AriaRole.Menuitem, new() { Name = "Sign out" }).ClickAsync();

        // Assert
        await _fixture.WaitForUrlAsync(page, url => new Uri(url).AbsolutePath == "/");
        await Assertions.Expect(page.Locator("#sign-in-user-name")).ToBeVisibleAsync();
        await page.GotoAsync($"{_fixture.ServerAddress}pages/Demo/Controls.md");
        await Assertions.Expect(page.Locator("#sign-in-user-name")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("user-menu")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
    }

    [Fact]
    public async Task WhenAPersonSignsOutInOneTab_ThenTheOtherTabOfTheBrowserIsSignedOutToo()
    {
        // Arrange
        var userName = TestNames.Create("tabs");
        await using var person = await _fixture.AddPersonAsync(userName, BuiltInRoles.ReaderName);
        var page = await _fixture.CreatePageAsync(SignedInAs.User(userName));
        await page.GotoAsync($"{_fixture.ServerAddress}pages/Demo/Controls.md");
        await page.WaitUntilInteractiveAsync();
        var otherPage = await page.Context.NewPageAsync();
        await otherPage.GotoAsync($"{_fixture.ServerAddress}pages/Demo/Controls.md");
        await otherPage.WaitUntilInteractiveAsync();
        await Assertions.Expect(otherPage.GetByTestId("user-menu")).ToBeVisibleAsync();
        // The user menu loads the script that reloads the tab once another tab signed out.
        await otherPage.WaitForFunctionAsync(
            "() => performance.getEntriesByType('resource').some(entry => entry.name.includes('/SignOutForm.'))");

        // Act
        await page.GetByTestId("user-menu").ClickAsync();
        await page.Locator(".mud-popover-open").GetByRole(AriaRole.Menuitem, new() { Name = "Sign out" }).ClickAsync();

        // Assert
        await Assertions.Expect(otherPage.Locator("#sign-in-user-name")).ToBeVisibleAsync();
        await Assertions.Expect(otherPage.GetByTestId("user-menu")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
        Assert.Equal("/pages/Demo/Controls.md", new Uri(otherPage.Url).AbsolutePath);
    }

    [Fact]
    public async Task WhenASignedInPageStaysOpenForAnHour_ThenItRequestsTheKeepAliveInTheBackground()
    {
        // Arrange
        var userName = TestNames.Create("panel");
        await using var person = await _fixture.AddPersonAsync(userName, BuiltInRoles.ReaderName);
        var page = await _fixture.CreatePageAsync(SignedInAs.User(userName));
        // For the whole context, so that the timer the script starts on the next page runs on this clock.
        await page.Clock.InstallAsync();
        // The fake clock hides the resource timing entries, so the script is awaited by its response.
        var script = page.WaitForResponseAsync(response => new Uri(response.Url).AbsolutePath.Contains("/UserMenu."));
        await page.GotoAsync($"{_fixture.ServerAddress}pages/Demo/Controls.md");
        await page.WaitUntilInteractiveAsync();
        // Resolves once the module ran, which started its timer.
        await page.EvaluateAsync("url => import(url).then(() => true)", (await script).Url);
        var keepAlive = page.WaitForResponseAsync(response => new Uri(response.Url).AbsolutePath == "/account/keep-alive");

        // Act
        await page.Clock.FastForwardAsync((long)TimeSpan.FromHours(1).TotalMilliseconds);

        // Assert
        Assert.Equal(204, (await keepAlive).Status);
    }

    private async Task SetAnonymousRolesAsync(IReadOnlyCollection<string> roles)
    {
        var result = await _fixture.CreateAdministration().SetRolesAsync(BuiltInUsers.AnonymousName, roles, CancellationToken.None);
        Assert.True(result.Succeeded, result.Error);
    }

    // Fills the new password of the form whose inputs start with idPrefix and submits it.
    private static async Task SetPasswordAsync(IPage page, string idPrefix)
    {
        await page.Locator($"#{idPrefix}-new").FillAsync(NewPassword);
        await page.Locator($"#{idPrefix}-confirm").FillAsync(NewPassword);
        await page.Locator($"#{idPrefix}-confirm").Locator("xpath=ancestor::form").GetByTestId("account-form-submit").ClickAsync();
    }

    // Loaded anew and interactive, with the person named in the user menu and no account dialog left.
    private static async Task AssertSignedInAsync(IPage page, string userName)
    {
        await Assertions.Expect(page.GetByTestId("user-menu")).ToBeVisibleAsync();
        await page.WaitUntilInteractiveAsync();
        await Assertions.Expect(page.Locator(".mud-dialog")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
        await page.GetByTestId("user-menu").ClickAsync();
        await Assertions.Expect(page.GetByTestId("user-menu-name")).ToHaveTextAsync(userName);
        await page.Keyboard.PressAsync("Escape");
    }
}
