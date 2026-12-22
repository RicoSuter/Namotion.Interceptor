using System.Text.RegularExpressions;
using HomeBlaze.Authorization;
using HomeBlaze.E2E.Tests.Infrastructure;
using Microsoft.Playwright;
using Namotion.Interceptor.Authorization;

namespace HomeBlaze.E2E.Tests;

/// <summary>
/// E2E tests for what the sidebar, the top bar and the start page show people and visitors with different roles, which all
/// come from one navigation tree that the server builds for everybody.
/// </summary>
[Collection(nameof(PlaywrightCollection))]
[Trait("Category", "Integration")]
public partial class NavigationAuthorizationTests : IAsyncLifetime
{
    private const string AllowedPage = "pages/Demo/Controls.md";

    private readonly PlaywrightFixture _fixture;
    private readonly string _guestRole = TestNames.Create("guest");

    public NavigationAuthorizationTests(PlaywrightFixture fixture)
    {
        _fixture = fixture;
    }

    // The guest reads the controls page and the members that lead to it, and nothing else.
    public Task InitializeAsync() => SaveGuestRoleAsync(isNew: true);

    public async Task DisposeAsync()
    {
        await SetRolesAsync(NameRules.AnonymousUserName);
        var roleStore = _fixture.CreateRoleAdministration();
        var result = await roleStore.DeleteRoleAsync(_guestRole, roleStore.GetConcurrencyStamp(_guestRole), CancellationToken.None);
        Assert.True(result.Succeeded, result.Error);
    }

    [Fact]
    public async Task WhenAVisitorMayReadOnePage_ThenNeitherTheFirstResponseNorTheOpenTabLinksAnother()
    {
        // Arrange
        await SetRolesAsync(NameRules.AnonymousUserName, _guestRole);
        var page = await _fixture.CreatePageAsync(SignedInAs.None);

        // Act
        var response = await page.GotoAsync($"{_fixture.ServerAddress}{AllowedPage}");
        var html = await response!.TextAsync();
        await page.WaitUntilInteractiveAsync();

        // Assert: the prerendered response, then the tab.
        Assert.Equal([AllowedPage], PageLink().Matches(html).Select(match => match.Groups[1].Value).Distinct());
        Assert.DoesNotContain("title=\"Dashboard\"", html, StringComparison.Ordinal);
        await Assertions.Expect(GetSidebarLinks(page)).ToHaveCountAsync(1);
        await Assertions.Expect(GetSidebarLinks(page)).ToHaveAttributeAsync("href", AllowedPage);
        await Assertions.Expect(page.Locator(".mud-navmenu").GetByRole(AriaRole.Button)).ToHaveCountAsync(1);
        await page.GetByTestId("app-bar-menu").GetByRole(AriaRole.Button).ClickAsync();
        var menu = page.Locator(".app-bar-menu-list");
        await Assertions.Expect(menu.GetByTestId("app-bar-menu-home")).ToBeVisibleAsync();
        await Assertions.Expect(menu.Locator("[href^='pages/']")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
    }

    [Fact]
    public async Task WhenAVisitorMayNotReadTheStartPage_ThenHomeDoesNotOpenIt()
    {
        // Arrange: the start page of an administrator is a page of the top bar.
        await SetRolesAsync(NameRules.AnonymousUserName, _guestRole);
        var page = await _fixture.CreatePageAsync(SignedInAs.None);

        // Act
        await page.GotoAsync(_fixture.ServerAddress);

        // Assert
        await _fixture.WaitForUrlAsync(page, url => new Uri(url).AbsolutePath != "/");
        Assert.Equal("/browser", new Uri(page.Url).AbsolutePath);
    }

    [Fact]
    public async Task WhenTheFirstPageOfTheTopBarIsNotReadable_ThenHomeOpensTheNextOneThatIs()
    {
        // Arrange: the dashboard is on the left of the top bar, the other page in its menu.
        await SaveGuestRoleAsync(isNew: false, "MenuPage.md");
        await SetRolesAsync(NameRules.AnonymousUserName, _guestRole);
        var page = await _fixture.CreatePageAsync(SignedInAs.None);

        // Act
        await page.GotoAsync(_fixture.ServerAddress);

        // Assert
        await _fixture.WaitForUrlAsync(page, url => new Uri(url).AbsolutePath != "/");
        Assert.Equal("/pages/MenuPage.md", new Uri(page.Url).AbsolutePath);
    }

    [Fact]
    public async Task WhenNoPageOfTheTopBarIsReadable_ThenHomeOpensTheFirstReadablePageOfTheSidebar()
    {
        // Arrange: two pages next to the folders, of which the guest reads the second.
        var name = TestNames.Create("start");
        var (secretPath, openPath) = (_fixture.GetPagePath($"{name}-a.md"), _fixture.GetPagePath($"{name}-b.md"));
        await SaveGuestRoleAsync(isNew: false, $"{name}-b.md");
        await SetRolesAsync(NameRules.AnonymousUserName, _guestRole);
        try
        {
            await File.WriteAllTextAsync(secretPath, "# Secret\n");
            await File.WriteAllTextAsync(openPath, "# Open\n");
            await _fixture.ReconcileStorageAsync();

            // Home opens a page once, so the navigation must hold the new pages before.
            var page = await _fixture.CreatePageAsync(SignedInAs.None);
            await page.GotoAsync($"{_fixture.ServerAddress}{AllowedPage}");
            await Assertions.Expect(page.Locator($".mud-navmenu a[href='pages/{name}-b.md']")).ToHaveCountAsync(1);
            await Assertions.Expect(page.Locator($".mud-navmenu a[href='pages/{name}-a.md']")).ToHaveCountAsync(0);

            // Act
            await page.GotoAsync(_fixture.ServerAddress);

            // Assert
            await _fixture.WaitForUrlAsync(page, url => new Uri(url).AbsolutePath != "/");
            Assert.Equal($"/pages/{name}-b.md", new Uri(page.Url).AbsolutePath);
        }
        finally
        {
            File.Delete(secretPath);
            File.Delete(openPath);
            await _fixture.ReconcileStorageAsync();
        }
    }

    [Fact]
    public async Task WhenTheRolesOfAPersonChange_ThenTheirOpenTabFollowsAndTheTabOfAnotherStays()
    {
        // Arrange
        var userName = TestNames.Create("changing");
        await using var person = await _fixture.AddPersonAsync(userName, BuiltInRoles.ReaderName);
        var page = await _fixture.CreatePageAsync(SignedInAs.User(userName));
        await page.GotoAsync($"{_fixture.ServerAddress}{AllowedPage}");
        await page.WaitUntilInteractiveAsync();
        await using var administrator = await _fixture.CreateAdministratorContextAsync();
        var administratorPage = await administrator.NewPageAsync();
        await administratorPage.GotoAsync($"{_fixture.ServerAddress}{AllowedPage}");
        await administratorPage.WaitUntilInteractiveAsync();
        await AssertShowsOtherPagesAsync(page);
        await AssertShowsOtherPagesAsync(administratorPage);

        // Act
        await SetRolesAsync(userName, _guestRole);

        // Assert
        await AssertShowsOnlyTheAllowedPageAsync(page);
        await AssertShowsOtherPagesAsync(administratorPage);

        // Act
        await SetRolesAsync(userName, BuiltInRoles.ReaderName);

        // Assert
        await AssertShowsOtherPagesAsync(page);
    }

    [Fact]
    public async Task WhenAVisitorSignsInAndOut_ThenTheNavigationIsThatOfWhoeverIsSignedIn()
    {
        // Arrange
        await SetRolesAsync(NameRules.AnonymousUserName, _guestRole);
        var userName = TestNames.Create("visiting");
        await using var person = await _fixture.AddPersonAsync(userName, BuiltInRoles.ReaderName);
        var page = await _fixture.CreatePageAsync(SignedInAs.None);
        await page.GotoAsync($"{_fixture.ServerAddress}{AllowedPage}");
        await AssertShowsOnlyTheAllowedPageAsync(page);

        // Act & Assert: signed in
        await _fixture.SignInAsync(page, userName, PlaywrightFixture.Password, AllowedPage);
        await AssertShowsOtherPagesAsync(page);
        await page.WaitUntilInteractiveAsync();

        // Act & Assert: signed out, which loads Home again by itself
        await page.GetByTestId("user-menu").ClickAsync();
        await page.Locator(".mud-popover-open").GetByRole(AriaRole.Menuitem, new() { Name = "Sign out" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("user-menu-sign-in")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator(".mud-navmenu").GetByRole(AriaRole.Button)).ToHaveCountAsync(1);
        await Assertions.Expect(GetSidebarLinks(page)).ToHaveCountAsync(0);
        await Assertions.Expect(GetDashboardButton(page)).ToHaveCountAsync(0);
        await page.GotoAsync($"{_fixture.ServerAddress}{AllowedPage}");
        await AssertShowsOnlyTheAllowedPageAsync(page);
    }

    // The guest also reads these pages of the root, given by their file names.
    private async Task SaveGuestRoleAsync(bool isNew, params string[] pages)
    {
        var roleStore = _fixture.CreateRoleAdministration();
        var result = await roleStore.SaveRoleAsync(isNew ? null : _guestRole, new AuthorizationRole
        {
            Name = _guestRole,
            Allow =
            [
                new PermissionRule { Paths = ["Demo/Controls.md/**", .. pages.Select(page => page + "/**")], Actions = [PermissionAction.Read] },
                new PermissionRule { Paths = ["Children", "Demo/Children"], Actions = [PermissionAction.Read] }
            ]
        }, isNew ? null : roleStore.GetConcurrencyStamp(_guestRole), CancellationToken.None);
        Assert.True(result.Succeeded, result.Error);
    }

    private async Task SetRolesAsync(string userName, params string[] roles)
    {
        var result = await _fixture.CreateAdministration().SetRolesAsync(userName, roles, CancellationToken.None);
        Assert.True(result.Succeeded, result.Error);
    }

    // The folder of the allowed page opens by itself, so its pages are links of the sidebar.
    private static ILocator GetSidebarLinks(IPage page) => page.Locator(".mud-navmenu a[href^='pages/']");

    private static ILocator GetDashboardButton(IPage page) => page.Locator("header a[href='pages/Dashboard.md']");

    private static async Task AssertShowsOtherPagesAsync(IPage page)
    {
        await Assertions.Expect(page.Locator($".mud-navmenu a[href='{AllowedPage}']")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator(".mud-navmenu a[href='pages/Demo/Cards.md']")).ToHaveCountAsync(1);
        await Assertions.Expect(GetDashboardButton(page)).ToHaveCountAsync(1);
    }

    private static async Task AssertShowsOnlyTheAllowedPageAsync(IPage page)
    {
        await Assertions.Expect(GetSidebarLinks(page)).ToHaveCountAsync(1);
        await Assertions.Expect(GetSidebarLinks(page)).ToHaveAttributeAsync("href", AllowedPage);
        await Assertions.Expect(GetDashboardButton(page)).ToHaveCountAsync(0);
    }

    [GeneratedRegex("href=\"(pages/[^\"]*)\"")]
    private static partial Regex PageLink();
}
