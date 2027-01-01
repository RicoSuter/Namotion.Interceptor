using System.Collections.Immutable;
using System.Text.Json;
using System.Text.RegularExpressions;
using Bunit;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Metadata;
using HomeBlaze.History.Abstractions;
using HomeBlaze.Host.Components.Browser;
using HomeBlaze.Host.Components.Layout;
using HomeBlaze.Host.Services.Display;
using HomeBlaze.Host.Services.Navigation;
using HomeBlaze.Services;
using HomeBlaze.Services.Metadata;
using HomeBlaze.Storage;
using HomeBlaze.Storage.Abstractions.Metadata;
using HomeBlaze.Storage.Components.Tests;
using HomeBlaze.Storage.Files;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Host.Tests.Access;

/// <summary>A history store that knows no samples, so that the property panel offers the history of recorded states.</summary>
[InterceptorSubject]
public partial class EmptyHistoryStore : IHistoryStore
{
    public int Priority => 0;

    public ImmutableArray<HistoryCoverage> CoverageRanges => [];

    public IReadOnlySet<string> SupportedAggregations { get; } = new HashSet<string>();

    public Task<HistorySeries> QueryAsync(HistoryQuery query, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public ValueTask<HistoryPoint?> GetSampleAtOrBeforeAsync(string propertyPath, DateTimeOffset asOf, CancellationToken cancellationToken) =>
        ValueTask.FromResult<HistoryPoint?>(null);

    public ValueTask<HistoryPoint?> GetLastNumericSampleBeforeAsync(string propertyPath, DateTimeOffset before, CancellationToken cancellationToken) =>
        ValueTask.FromResult<HistoryPoint?>(null);
}

/// <summary>A subject that holds another one in a property, so that a subject can have several parents.</summary>
[InterceptorSubject]
public partial class TagFilterHolder
{
    public partial IInterceptorSubject? Content { get; set; }
}

/// <summary>
/// The navigation, the subject browser, the property panel and the tag filter show only the subjects, members and history
/// the viewer may see.
/// </summary>
public sealed partial class ReadSurfaceTests : BrowserTestContext
{
    private const string Tag = "kitchen";

    private PageTestGraph _graph = null!;
    private JsonFile _data = null!;
    private MarkdownFile _otherPage = null!;

    public ReadSurfaceTests()
    {
        Services.AddSingleton<NavigationTreeService>();
        Services.AddScoped<ViewerNavigation>();
    }

    public override async Task InitializeAsync()
    {
        _graph = await PageTestGraph.CreateAsync("Some text.");
        _otherPage = await _graph.AddPageAsync("other.md", "Other text.");
        _data = await _graph.AddJsonFileAsync("data.json", "{}");
        var rootManager = _graph.Services.GetRequiredService<RootManager>();
        rootManager.Root = _graph.Storage;
        Services.AddSingleton(rootManager);
        Services.AddSingleton(_graph.Services.GetRequiredService<SubjectPathResolver>());
    }

    private MarkdownFile Page => _graph.Page;

    [Fact]
    public void WhenTheViewerMayNotSeeAPage_ThenTheNavigationMenuDoesNotListIt()
    {
        // Arrange
        Permissions.NotReadable.Add(Page);

        // Act
        var menu = RenderNavigationMenu();

        // Assert
        var links = GetLinks(menu);
        Assert.DoesNotContain(links, link => link.Contains("page.md", StringComparison.Ordinal));
        Assert.Contains(links, link => link.Contains("other.md", StringComparison.Ordinal));
    }

    [Fact]
    public void WhenTheViewerMaySeeNothing_ThenTheNavigationMenuListsOnlyTheBrowser()
    {
        // Arrange
        Services.AddSingleton<IUserPermissions>(FixedPermissions.DenyAll);

        // Act
        var menu = RenderNavigationMenu();

        // Assert
        Assert.Equal(["browser"], GetLinks(menu));
    }

    [Fact]
    public void WhenTheViewerLosesSightOfAPage_ThenTheNavigationMenuDropsIt()
    {
        // Arrange
        var menu = RenderNavigationMenu();
        Assert.Contains(GetLinks(menu), link => link.Contains("page.md", StringComparison.Ordinal));

        // Act
        Permissions.NotReadable.Add(Page);
        Permissions.RaiseChanged();

        // Assert
        menu.WaitForAssertion(() => Assert.DoesNotContain(GetLinks(menu), link => link.Contains("page.md", StringComparison.Ordinal)));
    }

    [Fact]
    public void WhenTheViewerMayNotReadAMember_ThenThePropertyPanelDoesNotListIt()
    {
        // Arrange
        Permissions.CannotRead.Add(_graph.DoorIsOpen);

        // Act
        var panel = RenderPanel(_graph.Door);

        // Assert
        var names = GetValueNames(panel);
        Assert.DoesNotContain(_graph.DoorIsOpen.GetDisplayName(), names);
        Assert.Contains(_graph.DoorIsLocked.GetDisplayName(), names);
    }

    [Fact]
    public void WhenTheViewerMayNotReadTheHistoryOfAMember_ThenThePropertyPanelOffersNoHistoryOfIt()
    {
        // Arrange
        _ = new EmptyHistoryStore(((IInterceptorSubject)_graph.Storage).Context);
        Permissions.CannotReadHistory.Add(_graph.DoorIsOpen);

        // Act
        var panel = RenderPanel(_graph.Door);

        // Assert
        var historyLinks = panel.FindAll("[data-testid='subject-pane-value'] [title='Show history']").Select(link => link.TextContent).ToList();
        Assert.DoesNotContain(historyLinks, text => text.Contains(_graph.DoorIsOpen.GetDisplayName(), StringComparison.Ordinal));
        Assert.Contains(historyLinks, text => text.Contains(_graph.DoorIsLocked.GetDisplayName(), StringComparison.Ordinal));
    }

    [Fact]
    public void WhenTheViewerMayNotReadAnOperation_ThenThePropertyPanelDoesNotListIt()
    {
        // Arrange
        var createMarkdownFile = ((IInterceptorSubject)_graph.Storage).TryGetMethodMember(nameof(FluentStorageContainer.CreateMarkdownFileAsync))!;
        Permissions.CannotRead.Add(createMarkdownFile);

        // Act
        var panel = RenderPanel(_graph.Storage);

        // Assert
        var buttons = panel.FindAll("button.subject-pane-method").Select(button => button.TextContent.Trim()).ToList();
        Assert.DoesNotContain("Create Markdown File", buttons);
        Assert.Contains("Create", buttons);
    }

    [Fact]
    public void WhenTheViewerMayNotSeeAChild_ThenThePropertyPanelDoesNotListIt()
    {
        // Arrange
        Permissions.NotReadable.Add(Page);

        // Act
        var panel = RenderPanel(_graph.Storage);

        // Assert
        var children = panel.FindAll(".subject-pane-child-name").Select(child => child.TextContent).ToList();
        Assert.DoesNotContain("Page", children);
        Assert.Contains("Other", children);
    }

    [Fact]
    public void WhenTheViewerMayNotSeeASubject_ThenItsPaneInTheBrowserRendersAsForAPathThatLeadsNowhere()
    {
        // Arrange
        Permissions.NotReadable.Add(Page);

        // Act
        var hidden = Normalize(RenderBrowser("page.md").Markup);
        var missing = Normalize(RenderBrowser("nothing.md").Markup);
        var shown = Normalize(RenderBrowser("other.md").Markup);

        // Assert
        Assert.Equal(missing, hidden);
        Assert.NotEqual(missing, shown);
    }

    [Fact]
    public void WhenTheViewerMayNotSeeTheRoot_ThenTheBrowserShowsNoPane()
    {
        // Arrange
        var shown = RenderBrowser("other.md").FindAll("[data-testid='subject-pane']").Count;
        Permissions.NotReadable.Add(_graph.Storage);

        // Act
        var browser = RenderBrowser("other.md");

        // Assert
        Assert.Empty(browser.FindAll("[data-testid='subject-pane']"));
        Assert.Equal(2, shown);
    }

    [Fact]
    public void WhenTheViewerLosesAndRegainsSightOfTheRoot_ThenTheBrowserClosesAllPanesAndShowsThemAgain()
    {
        // Arrange
        var navigationManager = Services.GetRequiredService<NavigationManager>();
        navigationManager.NavigateTo("/browser/page.md");
        var browser = RenderBrowser("page.md");
        Assert.Equal(2, browser.FindAll("[data-testid='subject-pane']").Count);

        // Act
        Permissions.NotReadable.Add(_graph.Storage);
        Permissions.RaiseChanged();

        // Assert
        browser.WaitForAssertion(() => Assert.Empty(browser.FindAll("[data-testid='subject-pane']")));
        Assert.EndsWith("/browser/page.md", navigationManager.Uri, StringComparison.Ordinal);

        // Act
        Permissions.NotReadable.Remove(_graph.Storage);
        Permissions.RaiseChanged();

        // Assert
        browser.WaitForAssertion(() => Assert.Equal(2, browser.FindAll("[data-testid='subject-pane']").Count));
    }

    [Fact]
    public void WhenTheViewerGainsSightOfTheRoot_ThenTheOpenBrowserShowsThePanesOfItsAddress()
    {
        // Arrange
        Permissions.NotReadable.Add(_graph.Storage);
        var browser = RenderBrowser("page.md");
        Assert.Empty(browser.FindAll("[data-testid='subject-pane']"));

        // Act
        Permissions.NotReadable.Remove(_graph.Storage);
        Permissions.RaiseChanged();

        // Assert
        browser.WaitForAssertion(() => Assert.Equal(2, browser.FindAll("[data-testid='subject-pane']").Count));
    }

    [Fact]
    public void WhenTheViewerLosesSightOfAShownSubject_ThenTheBrowserClosesItsPane()
    {
        // Arrange
        var browser = RenderBrowser("page.md");
        Assert.Equal(2, browser.FindAll("[data-testid='subject-pane']").Count);

        // Act
        Permissions.NotReadable.Add(Page);
        Permissions.RaiseChanged();

        // Assert
        browser.WaitForAssertion(() => Assert.Single(browser.FindAll("[data-testid='subject-pane']")));
    }

    [Fact]
    public async Task WhenTheViewerMayNotSeeATaggedSubject_ThenTheTagFilterDoesNotListIt()
    {
        // Arrange
        SetTag(Page);
        SetTag(_data);
        Permissions.NotReadable.Add(Page);
        var provider = Render<MudDialogProvider>();

        // Act
        await provider.InvokeAsync(() => MetadataTagFilterDialog.ShowAsync(Services.GetRequiredService<IDialogService>(), Tag));

        // Assert
        var items = provider.FindAll("[data-testid='metadata-tag-filter-item']").Select(item => item.TextContent).ToList();
        Assert.DoesNotContain(items, item => item.Contains("/page.md", StringComparison.Ordinal));
        Assert.Contains(items, item => item.Contains("/data.json", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenAChildTheViewerMayNotSeeIsBetweenTheReorderedChildren_ThenItKeepsItsPlace()
    {
        // Arrange
        Permissions.NotReadable.Add(_otherPage);
        var panel = RenderPanel(_graph.Storage);
        await panel.Find("[data-testid='reorder-children-button']").ClickAsync(new MouseEventArgs());
        Assert.Equal(["data.json", "other.md", "page.md"], ChildOrdering.GetOrderedNames(_graph.Storage));

        // Act
        await panel.InvokeAsync(() => panel.Instance.OnChildDropped("page.md", "data.json"));

        // Assert
        var written = JsonDocument.Parse(await _graph.ReadTextAsync(".metadata.json")).RootElement.GetProperty(MetadataKeys.Order);
        Assert.Equal(["page.md", "other.md", "data.json"], written.EnumerateArray().Select(name => name.GetString()));
    }

    [Fact]
    public void WhenAMetadataLinkLeadsToASubjectTheViewerMayNotSee_ThenTheSummaryRendersItLikeALinkThatLeadsNowhere()
    {
        // Arrange
        var shown = RenderSummary("/other.md");
        Permissions.NotReadable.Add(_otherPage);

        // Act
        var hidden = RenderSummary("/other.md");
        var missing = RenderSummary("/nothing.md");

        // Assert
        Assert.Equal(missing, hidden);
        Assert.NotEqual(missing, shown);
    }

    [Fact]
    public void WhenAMetadataLinkLeadsToAPropertyTheViewerMayNotRead_ThenTheSummaryRendersItLikeALinkThatLeadsNowhere()
    {
        // Arrange
        var doorPath = _graph.Services.GetRequiredService<SubjectPathResolver>().GetPath(_graph.Door, PathStyle.Canonical);
        var shown = RenderSummary($"{doorPath}/{nameof(TestDoor.IsOpen)}");
        Permissions.CannotRead.Add(_graph.DoorIsOpen);

        // Act
        var hidden = RenderSummary($"{doorPath}/{nameof(TestDoor.IsOpen)}");
        var missing = RenderSummary($"{doorPath}/Nothing");

        // Assert
        Assert.Equal(missing, hidden);
        Assert.NotEqual(missing, shown);
    }

    [Fact]
    public async Task WhenAMetadataLinkInTheSummaryDialogLeadsToASubjectTheViewerMayNotSee_ThenItRendersLikeALinkThatLeadsNowhere()
    {
        // Arrange
        Permissions.NotReadable.Add(_otherPage);
        var provider = Render<MudDialogProvider>();
        var dialogService = Services.GetRequiredService<IDialogService>();

        // Act
        await provider.InvokeAsync(() => MetadataSummaryDialog.ShowAsync(dialogService, "Hidden", CreateLinkMetadata("/other.md"), edit: null));
        await provider.InvokeAsync(() => MetadataSummaryDialog.ShowAsync(dialogService, "Missing", CreateLinkMetadata("/nothing.md"), edit: null));
        await provider.InvokeAsync(() => MetadataSummaryDialog.ShowAsync(dialogService, "Shown", CreateLinkMetadata("/data.json"), edit: null));

        // Assert
        var summaries = provider.FindAll("[data-testid='metadata-summary']");
        Assert.Equal(3, summaries.Count);
        Assert.Equal(Normalize(summaries[1].OuterHtml.Replace("/nothing.md", "{path}")), Normalize(summaries[0].OuterHtml.Replace("/other.md", "{path}")));
        Assert.DoesNotContain("Broken link", summaries[2].OuterHtml);
        Assert.Contains("Broken link", summaries[0].OuterHtml);
    }

    [Fact]
    public void WhenTheViewerMayNotReadTheMetadataOfASubject_ThenThePropertyPanelShowsNoneOfIt()
    {
        // Arrange
        SetTag(Page);
        var shown = RenderPanel(Page).FindAll("[data-testid='metadata-tag']").Count;
        Permissions.CannotRead.Add(Page.TryGetRegisteredSubject()!.TryGetProperty(KnownAttributes.Metadata)!);

        // Act
        var panel = RenderPanel(Page);

        // Assert
        Assert.Empty(panel.FindAll("[data-testid='metadata-tag']"));
        Assert.Equal(1, shown);
    }

    [Fact]
    public async Task WhenTheViewerMayNotReadTheMetadataOfATaggedSubject_ThenTheTagFilterDoesNotListIt()
    {
        // Arrange
        SetTag(Page);
        SetTag(_data);
        Permissions.CannotRead.Add(Page.TryGetRegisteredSubject()!.TryGetProperty(KnownAttributes.Metadata)!);
        var provider = Render<MudDialogProvider>();

        // Act
        await provider.InvokeAsync(() => MetadataTagFilterDialog.ShowAsync(Services.GetRequiredService<IDialogService>(), Tag));

        // Assert
        var items = provider.FindAll("[data-testid='metadata-tag-filter-item']").Select(item => item.TextContent).ToList();
        Assert.DoesNotContain(items, item => item.Contains("/page.md", StringComparison.Ordinal));
        Assert.Contains(items, item => item.Contains("/data.json", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenTheFirstMemberThatHoldsATaggedSubjectIsNotReadable_ThenTheTagFilterListsItThroughAReadableOne()
    {
        // Arrange
        var (first, _) = AddTaggedSubjectWithTwoHolders();
        Permissions.CannotRead.Add(first.TryGetRegisteredSubject()!.TryGetProperty(nameof(TagFilterHolder.Content))!);
        var provider = Render<MudDialogProvider>();

        // Act
        await provider.InvokeAsync(() => MetadataTagFilterDialog.ShowAsync(Services.GetRequiredService<IDialogService>(), Tag));

        // Assert
        var item = Assert.Single(provider.FindAll("[data-testid='metadata-tag-filter-item']")).TextContent;
        Assert.Contains("/second/Content", item, StringComparison.Ordinal);
        Assert.DoesNotContain("first", item, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenNoMemberThatHoldsATaggedSubjectIsReadable_ThenTheTagFilterDoesNotListIt()
    {
        // Arrange
        var (first, second) = AddTaggedSubjectWithTwoHolders();
        Permissions.CannotRead.Add(first.TryGetRegisteredSubject()!.TryGetProperty(nameof(TagFilterHolder.Content))!);
        Permissions.CannotRead.Add(second.TryGetRegisteredSubject()!.TryGetProperty(nameof(TagFilterHolder.Content))!);
        var provider = Render<MudDialogProvider>();

        // Act
        await provider.InvokeAsync(() => MetadataTagFilterDialog.ShowAsync(Services.GetRequiredService<IDialogService>(), Tag));

        // Assert
        Assert.Empty(provider.FindAll("[data-testid='metadata-tag-filter-item']"));
    }

    [Fact]
    public async Task WhenTheViewerMayWriteButNotReadTheMetadataOfASubject_ThenTheEditDialogShowsNoneOfIt()
    {
        // Arrange
        SetMetadata(Page, ImmutableDictionary<string, JsonElement>.Empty.Add(MetadataKeys.Notes, JsonSerializer.SerializeToElement("Hidden note")));
        var provider = Render<MudDialogProvider>();
        var dialogService = Services.GetRequiredService<IDialogService>();
        await provider.InvokeAsync(() => MetadataEditDialog.ShowAsync(dialogService, Page, "Readable"));
        Permissions.CannotRead.Add(Page.TryGetRegisteredSubject()!.TryGetProperty(KnownAttributes.Metadata)!);

        // Act
        await provider.InvokeAsync(() => MetadataEditDialog.ShowAsync(dialogService, Page, "Hidden"));

        // Assert
        var dialogs = provider.FindAll("[data-testid='metadata-edit-dialog']");
        Assert.Equal(2, dialogs.Count);
        Assert.Contains("Hidden note", dialogs[0].OuterHtml);
        Assert.DoesNotContain("Hidden note", dialogs[1].OuterHtml);
    }

    [Fact]
    public async Task WhenATagIsOnlyOnASubjectTheViewerMayNotSee_ThenTheEditDialogDoesNotSuggestIt()
    {
        // Arrange
        SetMetadata(_otherPage, ImmutableDictionary<string, JsonElement>.Empty.Add(MetadataKeys.Tags, JsonSerializer.SerializeToElement(new[] { "hidden-tag" })));
        SetTag(_data);
        Permissions.NotReadable.Add(_otherPage);
        var provider = Render<MudDialogProvider>();

        // Act
        await provider.InvokeAsync(() => MetadataEditDialog.ShowAsync(Services.GetRequiredService<IDialogService>(), Page, "Metadata"));

        // Assert
        var search = provider.FindComponent<MudAutocomplete<string>>().Instance.SearchFunc;
        Assert.NotNull(search);
        var found = search(string.Empty, CancellationToken.None);
        Assert.NotNull(found);
        var suggestions = (await found).ToList();
        Assert.DoesNotContain("hidden-tag", suggestions);
        Assert.Contains(Tag, suggestions);
    }

    private string RenderSummary(string path) =>
        Normalize(Render<MetadataSummary>(parameters => parameters.Add(summary => summary.Metadata, CreateLinkMetadata(path))).Markup
            .Replace(path, "{path}", StringComparison.Ordinal));

    private static ImmutableDictionary<string, JsonElement> CreateLinkMetadata(string path) =>
        ImmutableDictionary<string, JsonElement>.Empty.Add(MetadataKeys.Links, JsonSerializer.SerializeToElement(new[] { new { path } }));

    // A tagged subject held first by the holder "first", then by "second", both children of the storage.
    private (TagFilterHolder First, TagFilterHolder Second) AddTaggedSubjectWithTwoHolders()
    {
        var tagged = new TagFilterHolder();
        var first = new TagFilterHolder { Content = tagged };
        var second = new TagFilterHolder { Content = tagged };
        _graph.Storage.Children = new Dictionary<string, IInterceptorSubject>(_graph.Storage.Children) { ["first"] = first, ["second"] = second };
        SetTag(tagged);
        return (first, second);
    }

    private static void SetTag(IInterceptorSubject subject) =>
        SetMetadata(subject, ImmutableDictionary<string, JsonElement>.Empty.Add(MetadataKeys.Tags, JsonSerializer.SerializeToElement(new[] { Tag })));

    private static void SetMetadata(IInterceptorSubject subject, ImmutableDictionary<string, JsonElement> values) =>
        subject.TryGetRegisteredSubject()!.AddProperty(KnownAttributes.Metadata, values.GetType(), _ => values, null);

    private IRenderedComponent<NavMenu> RenderNavigationMenu() =>
        Render<NavMenu>(parameters => parameters.Add(menu => menu.Root, _graph.Storage));

    private static List<string> GetLinks(IRenderedComponent<NavMenu> menu) =>
        menu.FindAll("a[href]").Select(link => link.GetAttribute("href")!).ToList();

    private static List<string> GetValueNames(IRenderedComponent<SubjectPropertyPanel> panel) =>
        panel.FindAll("[data-testid='subject-pane-value-name'], [data-testid='subject-pane-empty-values']")
            .Select(name => name.TextContent.Trim())
            .ToList();

    private IRenderedComponent<SubjectPropertyPanel> RenderPanel(IInterceptorSubject subject) =>
        Render<SubjectPropertyPanel>(parameters => parameters
            .Add(panel => panel.Subject, subject)
            .Add(panel => panel.SubjectRegistry, subject.Context.GetService<ISubjectRegistry>()));

    private IRenderedComponent<SubjectBrowser> RenderBrowser(string path) =>
        Render<SubjectBrowser>(parameters => parameters.Add(browser => browser.Path, path));

    // The identifiers MudBlazor and the renderer generate differ from render to render.
    private static string Normalize(string markup) => GeneratedIdentifier().Replace(markup, "$1=\"\"");

    [GeneratedRegex("(?<=\\s)(id|for|aria-labelledby|aria-describedby|aria-controls|blazor:[A-Za-z]+)=\"[^\"]*\"")]
    private static partial Regex GeneratedIdentifier();
}
