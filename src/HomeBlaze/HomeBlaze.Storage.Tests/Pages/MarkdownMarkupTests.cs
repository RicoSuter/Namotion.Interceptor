using System.Net;
using HomeBlaze.Storage.Files;
using HomeBlaze.Storage.Internal;
using HomeBlaze.Storage.Internal.Templates;
using Namotion.Interceptor;

namespace HomeBlaze.Storage.Tests.Pages;

public class MarkdownMarkupTests
{
    private static readonly string Namespace = typeof(TestMeter).Namespace!;

    private static string?[] GetMarkup(params IInterceptorSubject[] children) =>
        MarkdownMarkup.GetRenderSegments(children, timeZone: null).Select(segment => segment.Html).ToArray();

    private static async Task<MarkdownFile> AddPageAsync(string text)
    {
        var fixture = await MarkdownPageFixture.CreateAsync();
        return await fixture.AddPageAsync("page.md", $$$"""
            :: {{{Namespace}}}.TestMeter#meter Power=1234.5
            ::

            {{{text}}}
            """);
    }

    private static string GetPowerText(MarkdownFile page) =>
        WebUtility.HtmlEncode(page.Children.Values.OfType<RenderExpression>().Single().GetText(null));

    [Fact]
    public void WhenABlockStartsAtTheStartOfASegment_ThenTheHtmlBeforeIsMarkupOfItsOwn()
    {
        // Act
        var markup = GetMarkup(new HtmlSegment("x"), new HtmlSegment("<p>A</p>", [0]));

        // Assert
        Assert.Equal(new[] { "x", "<p>A</p>" }, markup);
    }

    [Fact]
    public void WhenABlockStartsAtTheEndOfASegment_ThenTheHtmlAfterIsMarkupOfItsOwn()
    {
        // Act
        var markup = GetMarkup(new HtmlSegment("<p>A</p>", [8]), new HtmlSegment("y"));

        // Assert
        Assert.Equal(new[] { "<p>A</p>", "y" }, markup);
    }

    [Fact]
    public void WhenABlockStartsInsideASegment_ThenEachPartIsMarkupOfItsOwn()
    {
        // Act
        var markup = GetMarkup(new HtmlSegment("x"), new HtmlSegment("<p>A</p><p>B</p>", [8]), new HtmlSegment("y"));

        // Assert
        Assert.Equal(new[] { "x<p>A</p>", "<p>B</p>y" }, markup);
    }

    [Fact]
    public void WhenCompleteBlocksAreRenderedTwice_ThenTheirMarkupIsTheSameStrings()
    {
        // Arrange
        var segment = new HtmlSegment("<p>A</p><p>B</p><p>C</p>", [0, 8, 16, 24]);

        // Act
        var first = GetMarkup(segment);
        var second = GetMarkup(segment);

        // Assert
        Assert.Equal(new[] { "<p>A</p>", "<p>B</p>", "<p>C</p>" }, first);
        Assert.All(first.Zip(second), pair => Assert.Same(pair.First, pair.Second));
    }

    [Fact]
    public async Task WhenAnExpressionIsInsideAParagraph_ThenItIsJoinedWithTheHtmlOfItsBlockOnly()
    {
        // Arrange
        var page = await AddPageAsync("First.\n\nSecond {{ meter/Power }} end.\n\nThird.");

        // Act
        var first = MarkdownMarkup.GetRenderSegments(page.Children.Values, timeZone: null);
        var second = MarkdownMarkup.GetRenderSegments(page.Children.Values, timeZone: null);

        // Assert
        Assert.Equal(
            new[] { null, "\n<p>First.</p>\n", $"<p>Second {GetPowerText(page)} end.</p>\n", "<p>Third.</p>\n" },
            first.Select(segment => segment.Html));
        Assert.IsType<TestMeter>(first[0].Widget);
        Assert.Same(first[1].Html, second[1].Html);
        Assert.Same(first[3].Html, second[3].Html);
    }

    [Fact]
    public async Task WhenAParagraphIsFollowedByAComment_ThenTheirMarkupIsTheSameStringOnEveryRender()
    {
        // Arrange
        var page = await AddPageAsync("First.\n\n<!-- note -->\n\nSecond {{ meter/Power }}.");

        // Act
        var first = MarkdownMarkup.GetRenderSegments(page.Children.Values, timeZone: null);
        var second = MarkdownMarkup.GetRenderSegments(page.Children.Values, timeZone: null);

        // Assert
        Assert.Equal(
            new[] { null, "\n<p>First.</p>\n<!-- note -->\n", $"<p>Second {GetPowerText(page)}.</p>\n" },
            first.Select(segment => segment.Html));
        Assert.Same(first[1].Html, second[1].Html);
    }

    [Fact]
    public async Task WhenTheParagraphBeforeACommentChanges_ThenTheirMarkupHasTheNewParagraph()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var page = await fixture.AddPageAsync("page.md", "First.\n\n<!-- note -->\n\nSecond.");

        // Act
        await fixture.UpdatePageAsync(page, "Changed.\n\n<!-- note -->\n\nSecond.");

        // Assert
        Assert.Equal(
            new[] { "<p>Changed.</p>\n<!-- note -->\n", "<p>Second.</p>\n" },
            MarkdownMarkup.GetRenderSegments(page.Children.Values, timeZone: null).Select(segment => segment.Html));
    }

    [Fact]
    public async Task WhenAnExpressionIsInARawHtmlAttribute_ThenItsBlockIsOneMarkupString()
    {
        // Arrange
        var page = await AddPageAsync("An <img alt=\"{{ meter/Power }}\"> image.\n\nAfter.");

        // Act
        var markup = MarkdownMarkup.GetRenderSegments(page.Children.Values, timeZone: null);

        // Assert
        Assert.Equal(
            new[] { null, $"\n<p>An <img alt=\"{GetPowerText(page)}\"> image.</p>\n", "<p>After.</p>\n" },
            markup.Select(segment => segment.Html));
    }

    [Fact]
    public async Task WhenTemplatesAreKept_ThenABlockWithAValueIsTheSameTemplateOnEveryRender()
    {
        // Arrange
        var page = await AddPageAsync("First.\n\nSecond {{ meter/Power }} end.\n\nThird.");
        var templates = new Dictionary<RenderExpression, MarkupTemplate?>();

        // Act
        var first = MarkdownMarkup.GetRenderSegments(page.Children.Values, timeZone: null, templates: templates);
        var second = MarkdownMarkup.GetRenderSegments(page.Children.Values, timeZone: null, templates: templates);

        // Assert
        Assert.Equal(new[] { null, "\n<p>First.</p>\n", null, "<p>Third.</p>\n" }, first.Select(segment => segment.Html));
        var template = first[2].Template!;
        Assert.Equal(
            new[]
            {
                MarkupTemplateFrameKind.OpenElement, MarkupTemplateFrameKind.Markup, MarkupTemplateFrameKind.Value,
                MarkupTemplateFrameKind.Markup, MarkupTemplateFrameKind.CloseElement, MarkupTemplateFrameKind.Markup
            },
            template.Frames.Select(frame => frame.Kind));
        Assert.Equal(page.Children.Values.OfType<RenderExpression>().Single().GetText(null), template.GetText(template.Frames[2], null));
        Assert.Same(template, second[2].Template);
    }

    [Fact]
    public async Task WhenAnAttributeHasSeveralValues_ThenItsTextIsJoinedFromThem()
    {
        // Arrange
        var page = await AddPageAsync("<div title=\"&lt;{{ meter/Power | raw }}&gt;{{ meter/Power | raw }}\"></div>");
        var templates = new Dictionary<RenderExpression, MarkupTemplate?>();

        // Act
        var segments = MarkdownMarkup.GetRenderSegments(page.Children.Values, timeZone: null, templates: templates);

        // Assert
        var template = segments.Single(segment => segment.Template is not null).Template!;
        var attribute = template.Frames.Single(frame => frame.Kind == MarkupTemplateFrameKind.Attribute);
        Assert.Equal("<1234.5>1234.5", template.GetText(attribute, null));
    }

    [Theory]
    [InlineData("<img src=\"{{ meter/Power | raw }}.png\">", "<img src=\"1234.5.png\">")]
    [InlineData("<pre class=\"mermaid\">A{{ meter/Power | raw }}</pre>", "<pre class=\"mermaid\">A1234.5</pre>")]
    [InlineData("<div>{{ meter/Power | raw }}", "<div>1234.5")]
    public async Task WhenABlockCannotBeATemplate_ThenItIsOneMarkupStringWithItsValues(string text, string expected)
    {
        // Arrange
        var page = await AddPageAsync(text);
        var templates = new Dictionary<RenderExpression, MarkupTemplate?>();

        // Act
        var first = MarkdownMarkup.GetRenderSegments(page.Children.Values, timeZone: null, templates: templates);
        var second = MarkdownMarkup.GetRenderSegments(page.Children.Values, timeZone: null, templates: templates);

        // Assert
        Assert.All(first.Concat(second), segment => Assert.Null(segment.Template));
        Assert.Contains(expected, string.Concat(first.Select(segment => segment.Html)));
        Assert.Contains(expected, string.Concat(second.Select(segment => segment.Html)));
        Assert.Null(Assert.Single(templates).Value);
    }

    [Fact]
    public async Task WhenAnExpressionHasAnError_ThenItsBlockIsOneMarkupStringWithTheError()
    {
        // Arrange
        var page = await AddPageAsync("Power {{ meter/Power | unknown }} W.");

        // Act
        var segments = MarkdownMarkup.GetRenderSegments(
            page.Children.Values, timeZone: null, templates: new Dictionary<RenderExpression, MarkupTemplate?>());

        // Assert
        Assert.All(segments, segment => Assert.Null(segment.Template));
        Assert.Contains("data-testid=\"expression-error\"", string.Concat(segments.Select(segment => segment.Html)));
    }

    [Fact]
    public async Task WhenAWidgetStandsBetweenTheTagsOfAnElement_ThenBothPartsStayMarkup()
    {
        // Arrange
        var page = await AddPageAsync(
            $"<div>\n<b>{{{{ meter/Power | raw }}}}</b>\n\n:: {Namespace}.TestMeter Power=1\n::\n\n<i>{{{{ meter/Power | raw }}}}</i>\n</div>");

        // Act
        var segments = MarkdownMarkup.GetRenderSegments(
            page.Children.Values, timeZone: null, templates: new Dictionary<RenderExpression, MarkupTemplate?>());

        // Assert
        Assert.All(segments, segment => Assert.Null(segment.Template));
        Assert.Equal(2, segments.Count(segment => segment.Html?.Contains("1234.5", StringComparison.Ordinal) == true));
        Assert.Equal(2, segments.Count(segment => segment.Widget is TestMeter));
    }

    [Fact]
    public async Task WhenTextIsGrouped_ThenABlockWithAValueStaysMarkup()
    {
        // Arrange
        var page = await AddPageAsync("Power {{ meter/Power | raw }} W.");

        // Act
        var segments = MarkdownMarkup.GetRenderSegments(
            page.Children.Values, timeZone: null, groupsText: true, new Dictionary<RenderExpression, MarkupTemplate?>());

        // Assert
        Assert.All(segments, segment => Assert.Null(segment.Template));
        Assert.Contains(segments, segment => segment.Html?.Contains("Power 1234.5 W.", StringComparison.Ordinal) == true);
    }
}
