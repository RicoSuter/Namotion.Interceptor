using System.Collections.Immutable;
using System.ComponentModel;
using System.Text.Json;
using Bunit;
using HomeBlaze.Abstractions;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Host.Components.Browser;
using HomeBlaze.Host.Components.Layout;
using HomeBlaze.Host.Services.Navigation;
using HomeBlaze.Host.TimeZones;
using HomeBlaze.Services;
using HomeBlaze.Services.Clients;
using HomeBlaze.Services.Components;
using HomeBlaze.Services.Metadata;
using HomeBlaze.Storage.Abstractions.Metadata;
using HomeBlaze.Storage.Components.Tests;
using HomeBlaze.Storage.Files;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Blazor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Attributes;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking.Recorder;
using AuthorizationService = HomeBlaze.Authorization.AuthorizationService;

namespace HomeBlaze.Host.Tests.Access;

/// <summary>A folder of the navigation.</summary>
[InterceptorSubject]
public partial class NavigationAccessFolder
{
    [InlinePaths]
    public partial Dictionary<string, IInterceptorSubject> Children { get; set; }

    public NavigationAccessFolder() => Children = [];
}

/// <summary>A folder whose child order throws while <see cref="IsFailing"/> is set, which fails every build of the navigation.</summary>
[InterceptorSubject]
public partial class NavigationAccessFailingFolder : IMetadataContainer
{
    [InlinePaths]
    public partial Dictionary<string, IInterceptorSubject> Children { get; set; }

    private int _orderReadCount;

    public bool IsFailing { get; set; }

    /// <summary>Gets how often the child order was read, which every build of the navigation does.</summary>
    public int OrderReadCount => Volatile.Read(ref _orderReadCount);

    public ImmutableArray<string> ChildOrder
    {
        get
        {
            Interlocked.Increment(ref _orderReadCount);
            return IsFailing ? throw new InvalidOperationException("The child order cannot be read.") : [];
        }
    }

    public NavigationAccessFailingFolder() => Children = [];
}

/// <summary>A subject that holds another one and that the navigation does not walk.</summary>
[Browsable(false)]
[InterceptorSubject]
public partial class NavigationAccessHiddenHolder
{
    public partial IInterceptorSubject? Content { get; set; }
}

/// <summary>What the sidebar and the top bar of an open tab show a viewer, and that they follow what the viewer may read.</summary>
public sealed class NavigationAccessTests : BrowserTestContext
{
    private PageTestGraph _graph = null!;
    private MarkdownFile _open = null!;
    private MarkdownFile _secret = null!;
    private MarkdownFile _topBarOpen = null!;
    private MarkdownFile _topBarSecret = null!;
    private MarkdownFile _menuSecret = null!;

    public NavigationAccessTests()
    {
        Services.AddBlazorSubjectTracking(options => options.ThrottleMilliseconds = 0);
        Services.AddSingleton<NavigationTreeService>();
        Services.AddScoped<ViewerNavigation>();
        Services.AddSingleton(new ClientCircuitService(TimeProvider.System, NullLogger<ClientCircuitService>.Instance));
        Services.AddSingleton(new CurrentClientCircuit());
        Services.AddSingleton<DeveloperModeService>();
        Services.AddSingleton<TimeZoneInterop>();
    }

    public override async Task InitializeAsync()
    {
        _graph = await PageTestGraph.CreateAsync("Some text.");
        _open = await _graph.AddPageAsync("open.md", "# Open Page");
        _secret = await _graph.AddPageAsync("secret.md", "# Secret Page");
        _topBarOpen = await _graph.AddPageAsync("topbar-open.md", CreateTopBarPage("Open Bar", "Left"));
        _topBarSecret = await _graph.AddPageAsync("topbar-secret.md", CreateTopBarPage("Secret Bar", "Right"));
        _menuSecret = await _graph.AddPageAsync("menu-secret.md", CreateTopBarPage("Secret Menu", "Menu"));
        _graph.Storage.Children = new Dictionary<string, IInterceptorSubject>
        {
            ["Mixed"] = new NavigationAccessFolder { Children = new() { ["open.md"] = _open, ["secret.md"] = _secret } },
            ["Vault"] = new NavigationAccessFolder { Children = new() { ["Cellar"] = new NavigationAccessFolder { Children = new() { ["secret.md"] = _secret } } } },
            ["topbar-open.md"] = _topBarOpen,
            ["topbar-secret.md"] = _topBarSecret,
            ["menu-secret.md"] = _menuSecret
        };

        Services.AddSingleton(_graph.Services.GetRequiredService<SubjectPathResolver>());
    }

    private static string CreateTopBarPage(string title, string alignment) => $"""
        ---
        title: {title}
        icon: Lock
        location: AppBar
        alignment: {alignment}
        ---

        Text.
        """;

    // After the last service: the tracking of the reads of a render asks whether the renderer is interactive.
    private void UseInteractiveRenderer() => SetRendererInfo(new RendererInfo("Server", isInteractive: true));

    private IRenderedComponent<NavMenu> RenderMenu()
    {
        UseInteractiveRenderer();
        return Render<NavMenu>(parameters => parameters.Add(menu => menu.Root, _graph.Storage));
    }

    private IRenderedComponent<AppBarItems> RenderAppBar()
    {
        UseInteractiveRenderer();
        return Render<AppBarItems>(parameters => parameters.Add(bar => bar.Root, _graph.Storage));
    }

    private static Task ExpandAsync(IRenderedComponent<NavMenu> menu, string folder) =>
        menu.FindAll("button.mud-nav-link").Single(button => button.TextContent.Contains(folder, StringComparison.Ordinal))
            .ClickAsync(new MouseEventArgs());

    private void HideSecrets()
    {
        Permissions.NotReadable.UnionWith([_secret, _topBarSecret, _menuSecret]);
        Permissions.RaiseChanged();
    }

    private void ShowSecrets()
    {
        Permissions.NotReadable.Clear();
        Permissions.RaiseChanged();
    }

    // Builds after the first one run only when the test advances the returned clock.
    private FakeTimeProvider UseManualBuilds()
    {
        var timeProvider = new FakeTimeProvider();
        Services.AddSingleton(services => new NavigationTreeService(
            services.GetRequiredService<SubjectComponentRegistry>(), services.GetRequiredService<SubjectPathResolver>(), timeProvider));
        return timeProvider;
    }

    // Longer than the default gap and debounce, and shorter than the wait for a retry on top of them.
    private static void AdvanceToNextBuild(FakeTimeProvider timeProvider) => timeProvider.Advance(TimeSpan.FromMilliseconds(150));

    private void AddToRoot(string key, IInterceptorSubject subject) =>
        _graph.Storage.Children = new Dictionary<string, IInterceptorSubject>(_graph.Storage.Children) { [key] = subject };

    // Changes are rendered in the order they were made, so a component that follows the structure renders this change
    // only once every earlier change is rendered, and together with any other component that follows the structure.
    private async Task ChangeStructureAndWaitForRendersAsync(string key, IInterceptorSubject subject)
    {
        var resolver = _graph.Services.GetRequiredService<SubjectPathResolver>();
        var renderedVersion = -1L;
        var listener = Render<PathsChangeListener>(parameters => parameters.Add(
            component => component.OnPathsChanged, () => Volatile.Write(ref renderedVersion, resolver.PathsVersion)));
        AddToRoot(key, subject);

        // Polled: the listener is told in its OnAfterRender, which runs after bUnit has checked a wait for that render.
        await AsyncTestHelpers.WaitUntilAsync(() => Volatile.Read(ref renderedVersion) == resolver.PathsVersion);
        await listener.InvokeAsync(() => { });
    }

    // The viewer reads everything but what is below /Archive, decided from the graph as in the application.
    private AuthorizationService UseRoleWithoutArchive() => UseRole(new AuthorizationRole
    {
        Name = "no-archive",
        Includes = [BuiltInRoles.ReaderName],
        Deny = [new PermissionRule { Paths = ["Archive/**"], Actions = [PermissionAction.Read] }]
    });

    // The viewer reads open.md, and of secret.md only its metadata, so that page is readable once it has metadata.
    private AuthorizationService UseRoleWithMetadataOfSecret() => UseRole(new AuthorizationRole
    {
        Name = "metadata",
        Allow = [new PermissionRule { Paths = ["Children", "open.md/**", "secret.md/" + KnownAttributes.Metadata], Actions = [PermissionAction.Read] }]
    });

    private AuthorizationService UseRole(AuthorizationRole role)
    {
        var context = ((IInterceptorSubject)_graph.Storage).Context;
        var service = new AuthorizationService(context, () => _graph.Storage);
        new Authorization.Authorization(context).ReplaceRoles([role]);
        Services.AddSingleton<IUserPermissions>(PrincipalPermissions.Create(service, [role.Name], PrincipalKind.Person, isAdministrator: false));
        return service;
    }

    private static void SetMetadata(IInterceptorSubject subject, ImmutableDictionary<string, JsonElement>? values) =>
        MetadataValues.Set(subject.TryGetRegisteredSubject()!, propertyName: null, values);

    // The app bar of the light mode is in the primary color, in which an icon in that color cannot be seen.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhenAPageOfTheTopBarIsOpen_ThenItsIconIsMarkedInAColorThatShowsOnTheBar(bool isDarkMode)
    {
        // Arrange
        UseInteractiveRenderer();
        var pageUrl = Render<AppBarItems>(parameters => parameters.Add(bar => bar.Root, _graph.Storage))
            .Find("a[title='Open Bar']").GetAttribute("href")!;
        Services.GetRequiredService<NavigationManager>().NavigateTo(pageUrl);

        // Act
        var bar = Render<AppBarItems>(parameters => parameters
            .Add(items => items.Root, _graph.Storage)
            .Add(items => items.IsDarkMode, isDarkMode));

        // Assert
        var open = bar.Find("a[title='Open Bar']").ClassList;
        var other = bar.Find("a[title='Secret Bar']").ClassList;
        Assert.Equal(isDarkMode, open.Contains("mud-primary-text"));
        Assert.Equal(!isDarkMode, open.Contains("app-bar-active"));
        Assert.DoesNotContain("mud-primary-text", other);
        Assert.DoesNotContain("app-bar-active", other);
    }

    [Fact]
    public async Task WhenPagesAreNotReadable_ThenTheMenuShowsNeitherThemNorTheFoldersThatHoldOnlyThem()
    {
        // Arrange
        HideSecrets();

        // Act
        var menu = RenderMenu();
        await ExpandAsync(menu, "Mixed");

        // Assert
        var shown = ShownTextAndAttributes(menu);
        Assert.Contains("open", shown, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret", shown, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Vault", shown, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Cellar", shown, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task WhenThePermissionsChangeInAnOpenTab_ThenTheExpandedMenuFollowsInBothDirections()
    {
        // Arrange
        var menu = RenderMenu();
        await ExpandAsync(menu, "Mixed");
        Assert.Contains("secret", ShownTextAndAttributes(menu), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Vault", ShownTextAndAttributes(menu), StringComparison.Ordinal);

        // Act & Assert
        HideSecrets();
        await menu.WaitForAssertionAsync(() =>
        {
            var shown = ShownTextAndAttributes(menu);
            Assert.DoesNotContain("secret", shown, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Vault", shown, StringComparison.Ordinal);
            Assert.Contains("open", shown, StringComparison.OrdinalIgnoreCase);
        });

        ShowSecrets();
        await menu.WaitForAssertionAsync(() =>
        {
            Assert.Contains("secret", ShownTextAndAttributes(menu), StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Vault", ShownTextAndAttributes(menu), StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task WhenAPageBecomesUnreadableWhileItsFolderIsCollapsed_ThenTheExpandedFolderDoesNotShowIt()
    {
        // Arrange
        var menu = RenderMenu();
        Assert.Contains("Mixed", ShownTextAndAttributes(menu), StringComparison.Ordinal);

        // Act
        HideSecrets();
        await ExpandAsync(menu, "Mixed");

        // Assert
        var shown = ShownTextAndAttributes(menu);
        Assert.Contains("open", shown, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret", shown, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WhenThePermissionsChangeInAnOpenTab_ThenTheTopBarAndItsMenuFollowInBothDirections()
    {
        // Arrange
        HideSecrets();
        var bar = RenderAppBar();

        // Act & Assert
        Assert.Contains("topbar-open.md", ShownTextAndAttributes(bar), StringComparison.Ordinal);
        Assert.DoesNotContain("secret", ShownTextAndAttributes(bar), StringComparison.OrdinalIgnoreCase);
        Assert.Empty(bar.FindComponent<AppBarMenu>().Instance.Pages);

        ShowSecrets();
        bar.WaitForAssertion(() => Assert.Contains("Secret Bar", ShownTextAndAttributes(bar), StringComparison.Ordinal));
        Assert.Equal(["Secret Menu"], bar.FindComponent<AppBarMenu>().Instance.Pages.Select(page => page.Title));

        HideSecrets();
        bar.WaitForAssertion(() => Assert.DoesNotContain("secret", ShownTextAndAttributes(bar), StringComparison.OrdinalIgnoreCase));
        Assert.Empty(bar.FindComponent<AppBarMenu>().Instance.Pages);
    }

    [Fact]
    public void WhenOnlyWhatTheRolesMatchChangesInTheGraph_ThenTheMenuOfAnOpenTabFollows()
    {
        // Arrange: the page becomes unreadable by a place that the navigation does not show, so the shared tree stays.
        using var service = UseRoleWithoutArchive();
        _graph.Storage.Children = new Dictionary<string, IInterceptorSubject> { ["open.md"] = _open, ["secret.md"] = _secret };
        var menu = RenderMenu();
        Assert.Contains("secret.md", ShownTextAndAttributes(menu), StringComparison.Ordinal);

        // Act & Assert
        _graph.Storage.Children = new Dictionary<string, IInterceptorSubject>(_graph.Storage.Children)
        {
            ["Archive"] = new NavigationAccessHiddenHolder { Content = _secret }
        };
        menu.WaitForAssertion(() => Assert.DoesNotContain("secret.md", ShownTextAndAttributes(menu), StringComparison.Ordinal));
        Assert.Contains("open.md", ShownTextAndAttributes(menu), StringComparison.Ordinal);

        _graph.Storage.Children = new Dictionary<string, IInterceptorSubject> { ["open.md"] = _open, ["secret.md"] = _secret };
        menu.WaitForAssertion(() => Assert.Contains("secret.md", ShownTextAndAttributes(menu), StringComparison.Ordinal));
    }

    [Fact]
    public void WhenAMemberAddedAtRunTimeMakesAPageReadable_ThenTheMenuOfAnOpenTabFollows()
    {
        // Arrange
        using var service = UseRoleWithMetadataOfSecret();
        _graph.Storage.Children = new Dictionary<string, IInterceptorSubject> { ["open.md"] = _open, ["secret.md"] = _secret };
        var menu = RenderMenu();
        Assert.Contains("open.md", ShownTextAndAttributes(menu), StringComparison.Ordinal);
        Assert.DoesNotContain("secret.md", ShownTextAndAttributes(menu), StringComparison.Ordinal);

        // Act
        SetMetadata(_secret, ImmutableDictionary<string, JsonElement>.Empty);

        // Assert
        menu.WaitForAssertion(() => Assert.Contains("secret.md", ShownTextAndAttributes(menu), StringComparison.Ordinal));
    }

    [Fact]
    public void WhenMetadataDecidesThatAPageIsShown_ThenItsValueIsNeitherReadNorChangesTheNavigation()
    {
        // Arrange
        using var service = UseRoleWithMetadataOfSecret();
        SetMetadata(_secret, ImmutableDictionary<string, JsonElement>.Empty);
        _graph.Storage.Children = new Dictionary<string, IInterceptorSubject> { ["open.md"] = _open, ["secret.md"] = _secret };
        var navigation = Services.GetRequiredService<ViewerNavigation>();
        var reads = new List<PropertyReference>();
        var graphVersion = service.GraphVersion;

        // Act: the first filter decides about every subject, as no answer is remembered yet.
        NavigationTree tree;
        using (ReadPropertyRecorder.RecordOnCurrentThread(new RecordingTarget(reads)))
        {
            tree = navigation.GetTree(_graph.Storage);
        }

        SetMetadata(_secret, null);

        // Assert
        Assert.Equal(["open.md", "secret.md"], tree.Items.Select(node => node.Item.Path.TrimStart('/')).Order());
        Assert.NotEmpty(reads);
        Assert.DoesNotContain(reads, read => read.Name.EndsWith(KnownAttributes.Metadata, StringComparison.Ordinal));
        Assert.Equal(graphVersion, service.GraphVersion);
        Assert.Same(tree, navigation.GetTree(_graph.Storage));
    }

    [Fact]
    public void WhenBuildsKeepFailingAndAPageBecomesUnreadable_ThenTheMenuOfAnOpenTabStillDropsIt()
    {
        // Arrange
        using var service = UseRoleWithoutArchive();
        var failing = new NavigationAccessFailingFolder { Children = new() { ["open.md"] = _open } };
        _graph.Storage.Children = new Dictionary<string, IInterceptorSubject>
        {
            ["Failing"] = failing, ["open.md"] = _open, ["secret.md"] = _secret
        };
        var menu = RenderMenu();
        Assert.Contains("secret.md", ShownTextAndAttributes(menu), StringComparison.Ordinal);

        // Act: no build succeeds from here on.
        failing.IsFailing = true;
        _graph.Storage.Children = new Dictionary<string, IInterceptorSubject>(_graph.Storage.Children)
        {
            ["Added"] = new NavigationAccessFolder { Children = new() { ["open.md"] = _open } },
            ["Archive"] = new NavigationAccessHiddenHolder { Content = _secret }
        };

        // Assert: the last tree stays, without the page.
        menu.WaitForAssertion(() => Assert.DoesNotContain("secret.md", ShownTextAndAttributes(menu), StringComparison.Ordinal));
        Assert.Contains("open.md", ShownTextAndAttributes(menu), StringComparison.Ordinal);
        Assert.DoesNotContain("Added", ShownTextAndAttributes(menu), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenAPageBecomesUnreadableBetweenTwoFailingBuilds_ThenTheMenuOfAnOpenTabDropsItWithoutAnotherBuild()
    {
        // Arrange
        using var service = UseRoleWithoutArchive();
        var timeProvider = UseManualBuilds();
        var failing = new NavigationAccessFailingFolder { Children = new() { ["open.md"] = _open } };
        _graph.Storage.Children = new Dictionary<string, IInterceptorSubject>
        {
            ["Failing"] = failing, ["open.md"] = _open, ["secret.md"] = _secret
        };
        var menu = RenderMenu();
        failing.IsFailing = true;
        AddToRoot("Added", new NavigationAccessFolder { Children = new() { ["open.md"] = _open } });
        AdvanceToNextBuild(timeProvider);
        await ChangeStructureAndWaitForRendersAsync("Unrelated", new NavigationAccessHiddenHolder());
        Assert.Contains("secret.md", ShownTextAndAttributes(menu), StringComparison.Ordinal);
        var orderReadCount = failing.OrderReadCount;

        // Act: the clock stands still, so the failed build is not retried.
        AddToRoot("Archive", new NavigationAccessHiddenHolder { Content = _secret });

        // Assert
        await menu.WaitForAssertionAsync(() => Assert.DoesNotContain("secret.md", ShownTextAndAttributes(menu), StringComparison.Ordinal));
        Assert.Contains("open.md", ShownTextAndAttributes(menu), StringComparison.Ordinal);
        Assert.DoesNotContain("Added", ShownTextAndAttributes(menu), StringComparison.Ordinal);
        Assert.Equal(orderReadCount, failing.OrderReadCount);
    }

    [Fact]
    public async Task WhenABuildSucceedsAfterFailedOnes_ThenAStructureChangeAloneDoesNotRenderTheMenuBeforeTheNextBuild()
    {
        // Arrange
        using var service = UseRoleWithoutArchive();
        var timeProvider = UseManualBuilds();
        var failing = new NavigationAccessFailingFolder { Children = new() { ["open.md"] = _open } };
        _graph.Storage.Children = new Dictionary<string, IInterceptorSubject>
        {
            ["Failing"] = failing, ["open.md"] = _open, ["secret.md"] = _secret
        };
        var menu = RenderMenu();
        failing.IsFailing = true;
        AddToRoot("Added", new NavigationAccessFolder { Children = new() { ["open.md"] = _open } });
        AdvanceToNextBuild(timeProvider);
        await ChangeStructureAndWaitForRendersAsync("Unrelated", new NavigationAccessHiddenHolder());
        failing.IsFailing = false;
        timeProvider.Advance(TimeSpan.FromMinutes(1));
        await menu.WaitForAssertionAsync(() => Assert.Contains("Added", ShownTextAndAttributes(menu), StringComparison.Ordinal));

        await ChangeStructureAndWaitForRendersAsync("Unrelated", new NavigationAccessHiddenHolder { Content = _open });
        var renderCount = menu.RenderCount;

        // Act
        await ChangeStructureAndWaitForRendersAsync("Archive", new NavigationAccessHiddenHolder { Content = _secret });

        // Assert
        Assert.Equal(renderCount, menu.RenderCount);
        Assert.Contains("secret.md", ShownTextAndAttributes(menu), StringComparison.Ordinal);

        AdvanceToNextBuild(timeProvider);
        await menu.WaitForAssertionAsync(() => Assert.DoesNotContain("secret.md", ShownTextAndAttributes(menu), StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenAnUnrelatedPageChanges_ThenAnExpandedFolderIsNotRenderedAgain()
    {
        // Arrange
        HideSecrets();
        var menu = RenderMenu();
        await ExpandAsync(menu, "Mixed");
        var folder = menu.FindComponents<NavFolder>().Single(candidate => candidate.Instance.Node.Item.Path.EndsWith("Mixed", StringComparison.Ordinal));
        var renderCount = folder.RenderCount;
        var node = folder.Instance.Node;

        // Act
        _graph.Storage.Children = new Dictionary<string, IInterceptorSubject>(_graph.Storage.Children) { ["another.md"] = await _graph.AddPageAsync("another.md", "Text.") };
        await menu.WaitForAssertionAsync(() => Assert.Contains("another.md", ShownTextAndAttributes(menu), StringComparison.Ordinal));
        Permissions.RaiseChanged();

        // Assert
        Assert.Same(node, folder.Instance.Node);
        Assert.Equal(renderCount, folder.RenderCount);
    }

    private sealed class RecordingTarget(List<PropertyReference> reads) : IReadPropertyRecorderTarget
    {
        public void OnRead(PropertyReference property) => reads.Add(property);
    }
}
