using Bunit;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Host.Components.Browser;
using HomeBlaze.Host.Preferences;
using HomeBlaze.Host.Services.Display;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using HomeBlaze.Services.Metadata;
using HomeBlaze.Storage.Abstractions.Metadata;
using HomeBlaze.Storage.Blazor.Files;
using HomeBlaze.Storage.Blazor.Tests;
using HomeBlaze.Storage.Metadata;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Blazor;

namespace HomeBlaze.Host.Tests.Access;

/// <summary>
/// A pane of the subject browser follows a subject that replaces the one it shows only when the viewer may see the
/// replacement, as the application tracks the reads of every render.
/// </summary>
public sealed class BrowserReplacementTests : BunitContext, IAsyncLifetime
{
    private readonly TestUserPermissions _permissions = new();
    private PageTestGraph _graph = null!;
    private TagFilterHolder _holder = null!;

    public BrowserReplacementTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices(options => options.PopoverOptions.CheckForPopoverProvider = false);
        Services.AddBlazorSubjectTracking(options => options.ThrottleMilliseconds = 0);
        Services.AddSingleton<IUserPermissions>(_permissions);
        Services.AddSingleton<ITimeZoneDisplay, TimeZoneDisplayService>();
        Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        Services.AddSingleton(new SubjectComponentRegistry(new TypeProvider().AddAssembly(typeof(MarkdownFileEditComponent).Assembly)));
        Services.AddSingleton<PropertyRowLayoutService>();
        Services.AddSingleton<MetadataLinkResolver>();
        Services.AddSingleton<IMetadataNotesFormat, MetadataNotesFormat>();
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor());
        Services.AddSingleton<BrowserPreferences>();
        AddBunitPersistentComponentState();
    }

    public async Task InitializeAsync()
    {
        _graph = await PageTestGraph.CreateAsync("Some text.");
        _holder = new TagFilterHolder { Content = new TagFilterHolder() };
        _graph.Storage.Children = new Dictionary<string, IInterceptorSubject>(_graph.Storage.Children) { ["holder"] = _holder };
        var rootManager = _graph.Services.GetRequiredService<RootManager>();
        rootManager.Root = _graph.Storage;
        Services.AddSingleton(rootManager);
        Services.AddSingleton(_graph.Services.GetRequiredService<SubjectPathResolver>());

        // After the last service: the tracking of the reads of a render asks whether the renderer is interactive.
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    // MudBlazor's services only dispose asynchronously, which xUnit 2 calls through IAsyncLifetime alone.
    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

    [Fact]
    public void WhenAShownSubjectIsReplacedByOneTheViewerMayNotSee_ThenTheBrowserClosesItsPane()
    {
        // Arrange
        var browser = RenderBrowser();
        Assert.Equal(3, browser.FindAll("[data-testid='subject-pane']").Count);
        var replacement = new TagFilterHolder();
        _permissions.CannotShow.Add(replacement);

        // Act
        _holder.Content = replacement;

        // Assert
        browser.WaitForAssertion(() => Assert.Equal(2, browser.FindAll("[data-testid='subject-pane']").Count));
    }

    [Fact]
    public void WhenAShownSubjectIsReplacedByOneTheViewerMaySee_ThenTheBrowserKeepsItsPane()
    {
        // Arrange
        var browser = RenderBrowser();
        var versionBefore = _graph.Services.GetRequiredService<SubjectPathResolver>().PathsVersion;

        // Act
        _holder.Content = new TagFilterHolder();

        // Assert
        browser.WaitForAssertion(() => Assert.NotEqual(versionBefore, _graph.Services.GetRequiredService<SubjectPathResolver>().PathsVersion));
        Assert.Equal(3, browser.FindAll("[data-testid='subject-pane']").Count);
    }

    private IRenderedComponent<SubjectBrowser> RenderBrowser() =>
        Render<SubjectBrowser>(parameters => parameters.Add(browser => browser.Path, "holder/Content"));
}
