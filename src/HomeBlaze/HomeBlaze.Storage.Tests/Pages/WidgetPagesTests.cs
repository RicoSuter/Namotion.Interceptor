using HomeBlaze.Abstractions;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components;
using HomeBlaze.Samples;
using HomeBlaze.Services;
using HomeBlaze.Storage.Files;
using HomeBlaze.Storage.Internal;
using HomeBlaze.Storage.Pages;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using static HomeBlaze.Storage.Tests.Pages.WidgetDocumentation;

namespace HomeBlaze.Storage.Tests.Pages;

/// <summary>
/// Loads the folder of the widget reference with the folder around it as the application does and checks that each
/// widget page shows what its samples promise, with the two shared sample motors of the folder.
/// </summary>
public class WidgetPagesTests : IClassFixture<AdministrationFolderFixture>
{
    private const string PumpPath = "../Pump";
    private const string FanPath = "../Fan";
    private const string MapPath = "../value-map.md/motorstate";

    private readonly DocumentationFolderFixture _folder;

    public WidgetPagesTests(AdministrationFolderFixture fixture)
    {
        _folder = fixture.Folder;
    }

    [Fact]
    public void WhenValueMapPageIsLoaded_ThenTheMapHasACaseWithTextPerMotorStatus()
    {
        // Act
        IPathScope page = _folder.FindPage(GetPagePath("value-map.md"));

        // Assert
        var map = Assert.IsType<ValueMap>(page.TryGetNamedSubject("motorstate"));
        Assert.Equal(Enum.GetNames<MotorStatus>(), map.Cases.Select(valueCase => valueCase.Value));
        Assert.All(map.Cases, valueCase => Assert.False(string.IsNullOrEmpty(valueCase.Text)));
    }

    [Theory]
    [InlineData("value-list.md")]
    [InlineData("value-tile.md")]
    [InlineData("indicator.md")]
    public void WhenValueWidgetPageIsLoaded_ThenEveryMapIsTheMapOfTheValueMapPage(string fileName)
    {
        // Arrange
        var map = Assert.IsType<ValueMap>(((IPathScope)_folder.FindPage(GetPagePath("value-map.md"))).TryGetNamedSubject("motorstate"));
        var resolver = _folder.Services.GetRequiredService<SubjectPathResolver>();

        // Act
        var widgets = DocumentationFolderFixture.FindSubjects(_folder.FindPage(GetPagePath(fileName)))
            .Select(subject => (Subject: subject, Map: subject switch
            {
                ValueRow row => row.Map,
                ValueTile tile => tile.Map,
                Indicator indicator => indicator.Map,
                _ => null
            }))
            .Where(widget => widget.Map is not null)
            .ToList();

        // Assert
        Assert.NotEmpty(widgets);
        Assert.All(widgets, widget => Assert.Equal(MapPath, widget.Map));
        Assert.All(widgets, widget => Assert.Same(map, resolver.ResolveScopedSubject(widget.Map!, PathStyle.Canonical, widget.Subject, FixedPermissions.Unrestricted)));
    }

    [Fact]
    public void WhenValueWidgetPagesAreLoaded_ThenEachHasTheSamplesOfItsSection()
    {
        // Act
        var valueList = DocumentationFolderFixture.FindSubjects(_folder.FindPage(GetPagePath("value-list.md")));
        var valueTile = DocumentationFolderFixture.FindSubjects(_folder.FindPage(GetPagePath("value-tile.md")));
        var indicator = DocumentationFolderFixture.FindSubjects(_folder.FindPage(GetPagePath("indicator.md")));
        var progress = DocumentationFolderFixture.FindSubjects(_folder.FindPage(GetPagePath("progress.md")));

        // Assert
        Assert.Equal((3, 1), (valueList.OfType<ValueList>().Count(), valueList.OfType<Progress>().Count()));
        Assert.Equal(
            [ValueTileKind.Box, ValueTileKind.Box, ValueTileKind.Box, ValueTileKind.Tile, ValueTileKind.Tile, ValueTileKind.Tile],
            valueTile.OfType<ValueTile>().Select(tile => tile.Kind));
        Assert.Equal([(140, 3)], valueTile.OfType<FlowLayout>().Select(flow => (flow.MinWidth, flow.Items.Length)));
        Assert.Equal(["1:1"], valueTile.OfType<GridLayout>().Select(grid => grid.CellAspectRatio));
        Assert.Equal([IndicatorKind.Chip, IndicatorKind.Icon, IndicatorKind.Icon, IndicatorKind.Chip], indicator.OfType<Indicator>().Select(widget => widget.Kind));
        Assert.Single(indicator.OfType<Card>());
        Assert.Equal(2, progress.OfType<Progress>().Count());
    }

    [Theory]
    [InlineData("value-list.md")]
    [InlineData("value-tile.md")]
    [InlineData("indicator.md")]
    [InlineData("progress.md")]
    public void WhenValueWidgetPageIsLoaded_ThenEveryValueWidgetReadsAPropertyOfASharedMotor(string fileName)
    {
        // Arrange
        var resolver = _folder.Services.GetRequiredService<SubjectPathResolver>();

        // Act
        var page = _folder.FindPage(GetPagePath(fileName));

        // Assert
        var subjects = DocumentationFolderFixture.FindSubjects(page);
        var widgetPaths = subjects.OfType<ValueRow>().Select(row => (Subject: (IInterceptorSubject)row, row.Path))
            .Concat(subjects.OfType<ValueTile>().Select(tile => (Subject: (IInterceptorSubject)tile, tile.Path)))
            .Concat(subjects.OfType<Indicator>().Select(widget => (Subject: (IInterceptorSubject)widget, widget.Path)))
            .Concat(subjects.OfType<Progress>().Select(bar => (Subject: (IInterceptorSubject)bar, bar.Path)))
            .Where(widget => widget.Path is not null)
            .ToList();
        Assert.NotEmpty(widgetPaths);
        Assert.All(widgetPaths, widget => Assert.True(
            widget.Path!.StartsWith(PumpPath + "/", StringComparison.Ordinal) || widget.Path.StartsWith(FanPath + "/", StringComparison.Ordinal),
            widget.Path));
        Assert.All(widgetPaths, widget => Assert.NotNull(resolver.ResolveScopedProperty(widget.Path!, PathStyle.Canonical, widget.Subject, FixedPermissions.Unrestricted)));
    }

    [Fact]
    public void WhenFlowLayoutPageIsLoaded_ThenTheFlowLayoutsHaveTheWidthsAndTheCellsOfTheirSamples()
    {
        // Act
        var page = _folder.FindPage(GetPagePath("flow-layout.md"));

        // Assert
        var subjects = DocumentationFolderFixture.FindSubjects(page);
        Assert.Equal([(320, 3), (120, 6), (600, 2)], subjects.OfType<FlowLayout>().Select(flow => (flow.MinWidth, flow.Items.Length)));
        Assert.Equal(["Pump", "Fan"], subjects.OfType<Widget>().Select(widget => Assert.IsType<Motor>(widget.ResolveSubject(widget.Path, FixedPermissions.Unrestricted)).Name));
    }

    [Fact]
    public void WhenTabLayoutPageIsLoaded_ThenTheTabLayoutsHaveTheTabsAndThePositionsOfTheirSamples()
    {
        // Act
        var page = _folder.FindPage(GetPagePath("tab-layout.md"));

        // Assert
        var layouts = DocumentationFolderFixture.FindSubjects(page).OfType<TabLayout>().ToList();
        string[] expectedTitles =
        [
            "Pump (WaterDrop), Fan (Air), Notes ()",
            "Motors (Settings), About (Info)",
            "Pump (WaterDrop), Fan (Air)",
            "Cards (Dashboard), Text (Notes)",
            "Pump (), Fan ()",
            "Pump (WaterDrop), Fan (Air)"
        ];
        Assert.Equal(expectedTitles, layouts.Select(layout => string.Join(", ", layout.Tabs.Select(tab => $"{tab.Title} ({tab.Icon})"))));

        // Tabs inside tabs: the first tab of the second layout holds the third layout.
        Assert.Contains(layouts[2], Assert.IsType<MarkdownFragment>(layouts[1].Tabs[0].Content).Children.Values);

        // Cards in a flow inside a tab.
        var flow = Assert.Single(Assert.IsType<MarkdownFragment>(layouts[3].Tabs[0].Content).Children.Values.OfType<FlowLayout>());
        Assert.Equal((320, 2), (flow.MinWidth, flow.Items.Length));
        Assert.All(flow.Items, item => Assert.Single(Assert.IsType<MarkdownFragment>(item).Children.Values.OfType<Card>()));

        // A tab layout inside a card with a footer.
        var card = Assert.Single(DocumentationFolderFixture.FindSubjects(page).OfType<Card>(), card => card.Title == "Motors");
        Assert.Contains(layouts[4], Assert.IsType<MarkdownFragment>(card.Content).Children.Values);
        Assert.NotNull(card.Footer);

        Assert.Equal(
            [TabPosition.Top, TabPosition.Top, TabPosition.Top, TabPosition.Top, TabPosition.Top, TabPosition.Left],
            layouts.Select(layout => layout.Position));

        var notes = Assert.IsType<MarkdownFragment>(layouts[0].Tabs[2].Content);
        Assert.NotEmpty(notes.Children.Items);
        Assert.All(notes.Children.Items, child => Assert.IsType<HtmlSegment>(child));

        // Every other tab has a name, which keeps it selected while the page is edited.
        IPathScope scope = page;
        string[] tabNames = ["pumptab", "fantab", "motorstab", "abouttab", "innerpump", "innerfan", "cardstab", "texttab", "cardpump", "cardfan", "sidepump", "sidefan"];
        IEnumerable<IInterceptorSubject?> namedTabs = layouts.SelectMany(layout => layout.Tabs).Where(tab => tab.Title != "Notes");
        Assert.Equal(namedTabs, tabNames.Select(scope.TryGetNamedSubject));
    }

    [Fact]
    public void WhenGridLayoutPageIsLoaded_ThenTheGridShowsTheMotorsAndItsLastCellHoldsACardWithText()
    {
        // Act
        IPathScope page = _folder.FindPage(GetPagePath("grid-layout.md"));

        // Assert
        var grid = Assert.IsType<GridLayout>(page.TryGetNamedSubject("motorgrid"));
        Assert.Equal((2, 2), (grid.Rows, grid.Columns));
        Assert.Equal(new (int?, int?, int)[] { (0, 0, 1), (0, 1, 1), (1, 0, 2) }, grid.Cells.Select(cell => (cell.Row, cell.Column, cell.ColumnSpan)));
        Assert.Equal(
            [PumpPath, FanPath],
            grid.Cells.Take(2).Select(cell => Assert.IsType<MarkdownFragment>(cell.Child).Children.Values.OfType<Widget>().Single().Path));

        var lastCell = Assert.IsType<MarkdownFragment>(grid.Cells[2].Child).Children.Values;
        var card = Assert.Single(lastCell.OfType<Card>());
        var body = Assert.IsType<MarkdownFragment>(card.Content).Children.Items;
        Assert.Empty(body.OfType<Widget>());
        Assert.Equal([$"{PumpPath}/TargetSpeed", $"{FanPath}/TargetSpeed"], body.OfType<RenderExpression>().Select(expression => expression.Text));
    }

    [Fact]
    public void WhenCanvasLayoutPageIsLoaded_ThenTheCanvasShowsTheMotorsInNodesThatFitANarrowWindow()
    {
        // Act
        IPathScope page = _folder.FindPage(GetPagePath("canvas-layout.md"));

        // Assert
        var canvas = Assert.IsType<CanvasLayout>(page.TryGetNamedSubject("plan"));
        Assert.Equal(
            [PumpPath, FanPath],
            canvas.Nodes.Select(node => Assert.IsType<MarkdownFragment>(node.Child).Children.Values.OfType<Widget>().Single().Path));

        // The content of a page is this wide in a window of 390 pixels.
        const int contentWidthOnAPhone = 358;
        Assert.All(canvas.Nodes, node => Assert.InRange(node.X + node.Width, 0, contentWidthOnAPhone));
        Assert.All(canvas.Nodes, node => Assert.InRange(node.Y + node.Height, 0, canvas.MinHeight!.Value));
    }

    [Fact]
    public void WhenExpansionPanelsPageIsLoaded_ThenThePanelsHaveTheModesOfTheirSamplesAndUseTheSharedMap()
    {
        // Act
        var page = _folder.FindPage(GetPagePath("expansion-panels.md"));

        // Assert
        var subjects = DocumentationFolderFixture.FindSubjects(page);
        var panels = subjects.OfType<ExpansionPanels>().ToList();
        Assert.Equal([false, true], panels.Select(layout => layout.Single));
        Assert.All(panels, layout => Assert.Equal([true, false], layout.Panels.Select(panel => panel.Expanded)));
        Assert.Equal(2, subjects.OfType<ValueList>().Count());
        Assert.All(subjects.OfType<ValueRow>().Where(row => row.Map is not null), row => Assert.Equal(MapPath, row.Map));
    }

    [Fact]
    public void WhenCardPageIsLoaded_ThenItsCardsAreThoseOfTheSamples()
    {
        // Act
        var page = _folder.FindPage(GetPagePath("card.md"));

        // Assert
        var cards = DocumentationFolderFixture.FindSubjects(page).OfType<Card>().ToList();
        Assert.Equal(8, cards.Count);

        var fullCard = cards[0];
        var body = Assert.IsType<MarkdownFragment>(fullCard.Content).Children.Items;
        Assert.Equal(("Pump", "WaterDrop"), (fullCard.Title, fullCard.Icon));
        Assert.Contains(body, child => child is RenderExpression);
        Assert.Contains(body, child => child is Widget);
        Assert.Contains("Target speed", MarkdownPageFixture.Html(Assert.IsType<MarkdownFragment>(fullCard.Footer).Children));

        var plainCard = cards[1];
        Assert.Equal((null, null, null), (plainCard.Title, plainCard.Icon, plainCard.Footer));

        var optionCard = cards[2];
        Assert.Equal(("Sample motor", "../pages.md", MudBlazor.Color.Primary, false, 6), (optionCard.Subtitle, optionCard.Href, optionCard.IconColor, optionCard.Outlined, optionCard.Elevation));
        Assert.Contains(Assert.IsType<MarkdownFragment>(optionCard.HeaderRight).Children.Items, child => child is RenderExpression { Text: $"{PumpPath}/Status" });

        var templateCard = cards[3];
        Assert.Equal(($"Pump {{{{ {PumpPath}/Status }}}}", $"Target {{{{ {PumpPath}/TargetSpeed }}}} RPM"), (templateCard.Title, templateCard.Subtitle));

        Assert.Equal(["Pump", "Fan", "Notes"], cards.Where(card => card.AspectRatio is not null).Select(card => card.Title));
        Assert.All(cards.Where(card => card.AspectRatio is not null), card => Assert.Equal("4:3", card.AspectRatio));
        var sizedCard = Assert.Single(cards, card => card.Height is not null);
        Assert.Equal(200, sizedCard.Height);
        Assert.Contains(Assert.IsType<MarkdownFragment>(sizedCard.Content).Children.Values, child => child is Widget);
        Assert.NotNull(sizedCard.Footer);
    }

    [Fact]
    public void WhenAlertPageIsLoaded_ThenItsAlertsHaveTheSeveritiesOfTheSamples()
    {
        // Act
        var page = _folder.FindPage(GetPagePath("alert.md"));

        // Assert
        var alerts = DocumentationFolderFixture.FindSubjects(page).OfType<Alert>().ToList();
        Assert.Equal([MudBlazor.Severity.Info, MudBlazor.Severity.Warning], alerts.Select(alert => alert.Severity));
        Assert.Equal(MudBlazor.Variant.Outlined, alerts[^1].Variant);
    }

    [Fact]
    public void WhenWidgetPageIsLoaded_ThenOneWidgetShowsThePumpAndTheOtherLeadsNowhere()
    {
        // Act
        var page = _folder.FindPage(GetPagePath("widget.md"));

        // Assert
        var widgets = DocumentationFolderFixture.FindSubjects(page).OfType<Widget>().ToList();
        Assert.Equal([PumpPath, PathToNothing], widgets.Select(widget => widget.Path));
        Assert.Equal("Pump", Assert.IsType<Motor>(widgets[0].ResolveSubject(widgets[0].Path, FixedPermissions.Unrestricted)).Name);
        Assert.Null(widgets[1].ResolveSubject(widgets[1].Path, FixedPermissions.Unrestricted));
    }
}
