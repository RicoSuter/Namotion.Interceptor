using Bunit;
using HomeBlaze.Components;
using HomeBlaze.Components.Abstractions.Attributes;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using HomeBlaze.Storage.Components.Files;
using HomeBlaze.Storage.Files;
using HomeBlaze.Storage.Internal;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBlaze.Storage.Components.Tests;

public sealed class RenderExpressionAccessTests : WidgetAccessTestBase
{
    public RenderExpressionAccessTests()
    {
        Services.AddSingleton<ITimeZoneDisplay, TimeZoneDisplayService>();
    }

    [Fact]
    public async Task WhenThePageExpressionReadsAPropertyTheUserMayNotRead_ThenItRendersEmpty()
    {
        // Arrange
        var graph = await PageTestGraph.CreateAsync("{{ door/IsOpen }}");
        Permissions.CannotRead.Add(graph.DoorIsOpen);

        // Act
        var rendered = RenderExpression(graph);

        // Assert
        Assert.Equal(string.Empty, rendered);
    }

    [Fact]
    public async Task WhenThePageExpressionReadsAPropertyTheUserMayRead_ThenItRenders()
    {
        // Arrange
        var graph = await PageTestGraph.CreateAsync("{{ door/IsOpen }}");

        // Act
        var rendered = RenderExpression(graph);

        // Assert
        Assert.Equal("Yes", rendered);
    }

    [Fact]
    public async Task WhenThePageExpressionReadsAPropertyTheUserMayNotRead_ThenItRendersAsForAPathThatLeadsNowhere()
    {
        // Arrange
        var readableGraph = await PageTestGraph.CreateAsync("{{ door/IsOpen | map:state }}");
        var hiddenGraph = await PageTestGraph.CreateAsync("{{ door/IsOpen | map:state }}");
        var missingGraph = await PageTestGraph.CreateAsync("{{ door/Nothing | map:state }}");
        Permissions.CannotRead.Add(hiddenGraph.DoorIsOpen);

        // Act
        var readable = RenderExpression(readableGraph);
        var hidden = RenderExpression(hiddenGraph);
        var missing = RenderExpression(missingGraph);

        // Assert
        Assert.Equal("open", readable);
        Assert.Equal("unknown", missing);
        Assert.Equal(missing, hidden);
    }

    [Fact]
    public async Task WhenACaseOfTheValueMapReadsAPropertyTheUserMayNotRead_ThenTheMapRendersAsForACaseWithAPathThatLeadsNowhere()
    {
        // Arrange
        var readableGraph = await PageTestGraph.CreateAsync("{{ door/IsOpen | map:lock }}");
        var hiddenGraph = await PageTestGraph.CreateAsync("{{ door/IsOpen | map:lock }}");
        var missingGraph = await PageTestGraph.CreateAsync("{{ door/IsOpen | map:wronglock }}");
        Permissions.CannotRead.Add(hiddenGraph.DoorIsLocked);

        // Act
        var readable = RenderExpression(readableGraph);
        var hidden = RenderExpression(hiddenGraph);
        var missing = RenderExpression(missingGraph);

        // Assert
        Assert.Equal("locked", readable);
        Assert.Equal(missing, hidden);
        Assert.DoesNotContain("locked", hidden);
    }

    [Theory]
    [InlineData("{{ door/IsOpen || door/IsLocked }}", "{{ door/Nothing || door/IsLocked }}")]
    [InlineData("{{ door/IsLocked || door/IsOpen }}", "{{ door/IsLocked || door/Nothing }}")]
    [InlineData("{{ door/IsOpen || not door/IsLocked }}", "{{ door/Nothing || not door/IsLocked }}")]
    [InlineData("{{ not door/IsLocked || door/IsOpen }}", "{{ not door/IsLocked || door/Nothing }}")]
    [InlineData("{{ door/IsOpen && door/IsLocked }}", "{{ door/Nothing && door/IsLocked }}")]
    [InlineData("{{ door/IsOpen == door/IsLocked }}", "{{ door/Nothing == door/IsLocked }}")]
    [InlineData("{{ door/IsOpen != door/IsLocked }}", "{{ door/Nothing != door/IsLocked }}")]
    public async Task WhenOneOperandOfAnExpressionIsAPropertyTheUserMayNotRead_ThenItRendersAsForThatOperandLeadingNowhere(string text, string missingText)
    {
        // Arrange
        var hiddenGraph = await PageTestGraph.CreateAsync(text);
        var missingGraph = await PageTestGraph.CreateAsync(missingText);
        Permissions.CannotRead.Add(hiddenGraph.DoorIsOpen);

        // Act
        var hidden = RenderExpression(hiddenGraph);
        var missing = RenderExpression(missingGraph);

        // Assert
        Assert.Equal(missing, hidden);
    }

    [Fact]
    public async Task WhenTheUserMayReadBothOperands_ThenTheExpressionRendersOtherwiseThanWithAnOperandThatLeadsNowhere()
    {
        // Arrange
        var readableGraph = await PageTestGraph.CreateAsync("{{ door/IsOpen && door/IsLocked }}");
        var missingGraph = await PageTestGraph.CreateAsync("{{ door/Nothing && door/IsLocked }}");

        // Act
        var readable = RenderExpression(readableGraph);
        var missing = RenderExpression(missingGraph);

        // Assert
        Assert.Equal("Yes", readable);
        Assert.NotEqual(missing, readable);
    }

    [Fact]
    public async Task WhenAPageShowsAnExpressionTheUserMayNotRead_ThenThePageRendersAsForAPathThatLeadsNowhere()
    {
        // Arrange
        var graph = await PageTestGraph.CreateAsync(string.Empty);
        var page = await graph.AddPageAsync("view.md", "Door: [{{ /page.md/door/IsOpen }}]");
        var missingPage = await graph.AddPageAsync("missing.md", "Door: [{{ /page.md/door/Nothing }}]");
        var readable = RenderContent(page);
        Permissions.CannotRead.Add(graph.DoorIsOpen);

        // Act
        var hidden = RenderContent(page);
        var missing = RenderContent(missingPage);

        // Assert
        Assert.Contains("Door: [Yes]", readable);
        Assert.Contains("Door: []", hidden);
        Assert.Equal(missing, hidden);
    }

    [Fact]
    public async Task WhenTheUserMayNoLongerReadThePropertyThatAPageShows_ThenThePageRendersItEmpty()
    {
        // Arrange
        var graph = await PageTestGraph.CreateAsync(string.Empty);
        var page = await graph.AddPageAsync("view.md", "Door: [{{ /page.md/door/IsOpen }}]");
        var rendered = Render<MarkdownContentView>(parameters => parameters
            .Add(component => component.Content, page)
            .Add(component => component.Children, page.Children));
        Assert.Contains("Door: [Yes]", rendered.Markup);

        // Act
        Permissions.CannotRead.Add(graph.DoorIsOpen);
        Permissions.RaiseChanged();

        // Assert
        rendered.WaitForAssertion(() => Assert.Contains("Door: []", rendered.Markup));
    }

    private string RenderExpression(PageTestGraph graph) =>
        graph.Page.Children.Items.OfType<RenderExpression>().Single().GetText(timeZone: null, Permissions);

    private string RenderContent(MarkdownFile page) =>
        Render<MarkdownContentView>(parameters => parameters
            .Add(component => component.Content, page)
            .Add(component => component.Children, page.Children)).Markup;
}
