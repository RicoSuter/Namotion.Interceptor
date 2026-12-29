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
        MarkdownMarkup.GetRenderSegments(children).Select(segment => segment.GetMarkup(null)).ToArray();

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
        var first = MarkdownMarkup.GetRenderSegments(page.Children.Values);
        var second = MarkdownMarkup.GetRenderSegments(page.Children.Values);

        // Assert
        Assert.Equal(
            new[] { null, "\n<p>First.</p>\n", $"<p>Second {GetPowerText(page)} end.</p>\n", "<p>Third.</p>\n" },
            first.Select(segment => segment.GetMarkup(null)));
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
        var first = MarkdownMarkup.GetRenderSegments(page.Children.Values);
        var second = MarkdownMarkup.GetRenderSegments(page.Children.Values);

        // Assert
        Assert.Equal(
            new[] { null, "\n<p>First.</p>\n<!-- note -->\n", $"<p>Second {GetPowerText(page)}.</p>\n" },
            first.Select(segment => segment.GetMarkup(null)));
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
            MarkdownMarkup.GetRenderSegments(page.Children.Values).Select(segment => segment.GetMarkup(null)));
    }

    [Fact]
    public async Task WhenAnExpressionIsInARawHtmlAttribute_ThenItsBlockIsOneMarkupString()
    {
        // Arrange
        var page = await AddPageAsync("An <img alt=\"{{ meter/Power }}\"> image.\n\nAfter.");

        // Act
        var markup = MarkdownMarkup.GetRenderSegments(page.Children.Values);

        // Assert
        Assert.Equal(
            new[] { null, $"\n<p>An <img alt=\"{GetPowerText(page)}\"> image.</p>\n", "<p>After.</p>\n" },
            markup.Select(segment => segment.GetMarkup(null)));
    }

    [Fact]
    public async Task WhenABlockHasAValue_ThenItsFramesReadTheCurrentValueOnEveryRender()
    {
        // Arrange
        var page = await AddPageAsync("First.\n\nSecond {{ meter/Power | raw }} end.\n\nThird.");

        // Act
        var segments = MarkdownMarkup.GetRenderSegments(page.Children.Values);

        // Assert
        Assert.Equal(new[] { null, "\n<p>First.</p>\n", null, "<p>Third.</p>\n" }, segments.Select(segment => segment.Html));
        Assert.Equal(new[] { true, true, false, true }, segments.Select(segment => segment.Frames.IsDefault));
        var frames = segments[2].Frames;
        Assert.Equal(
            new[]
            {
                MarkupTemplateFrameKind.OpenElement, MarkupTemplateFrameKind.Markup, MarkupTemplateFrameKind.Value,
                MarkupTemplateFrameKind.Markup, MarkupTemplateFrameKind.CloseElement, MarkupTemplateFrameKind.Markup
            },
            frames.Select(frame => frame.Kind));
        Assert.Equal("1234.5", frames[2].GetText(null));

        // Act: the same segments are rendered again.
        page.Children.Values.OfType<TestMeter>().Single().Power = 8;

        // Assert
        Assert.Equal("8", frames[2].GetText(null));
        Assert.Equal("<p>Second 8 end.</p>\n", segments[2].GetMarkup(null));
    }

    [Fact]
    public async Task WhenAnAttributeHasSeveralValues_ThenItsTextIsJoinedFromThem()
    {
        // Arrange
        var page = await AddPageAsync("<div title=\"&lt;{{ meter/Power | raw }}&gt;{{ meter/Power | raw }}\"></div>");

        // Act
        var segments = MarkdownMarkup.GetRenderSegments(page.Children.Values);

        // Assert
        var frames = segments.Single(segment => !segment.Frames.IsDefault).Frames;
        var attribute = frames.Single(frame => frame.Kind == MarkupTemplateFrameKind.Attribute);
        Assert.Equal("<1234.5>1234.5", attribute.GetText(null));
    }

    [Theory]
    [InlineData("<img src=\"{{ meter/Power | raw }}.png\">", "<img src=\"1234.5.png\">")]
    [InlineData("<pre class=\"mermaid\">A{{ meter/Power | raw }}</pre>", "<pre class=\"mermaid\">A1234.5</pre>")]
    [InlineData("<div>{{ meter/Power | raw }}", "<div>1234.5")]
    [InlineData("Power {{ meter/Power | unknown }} W.", "data-testid=\"expression-error\"")]
    public async Task WhenABlockCannotBeRenderedInPlace_ThenItIsOneMarkupStringWithItsValues(string text, string expected)
    {
        // Arrange
        var page = await AddPageAsync(text);

        // Act
        var segments = MarkdownMarkup.GetRenderSegments(page.Children.Values);

        // Assert
        Assert.All(segments, segment => Assert.True(segment.Frames.IsDefault));
        Assert.Contains(expected, string.Concat(segments.Select(segment => segment.GetMarkup(null))));
    }

    [Fact]
    public async Task WhenAWidgetStandsBetweenTheTagsOfAnElement_ThenBothPartsStayMarkup()
    {
        // Arrange
        var page = await AddPageAsync(
            $"<div>\n<b>{{{{ meter/Power | raw }}}}</b>\n\n:: {Namespace}.TestMeter Power=1\n::\n\n<i>{{{{ meter/Power | raw }}}}</i>\n</div>");

        // Act
        var segments = MarkdownMarkup.GetRenderSegments(page.Children.Values);

        // Assert
        Assert.All(segments, segment => Assert.True(segment.Frames.IsDefault));
        Assert.Equal(2, segments.Count(segment => segment.GetMarkup(null)?.Contains("1234.5", StringComparison.Ordinal) == true));
        Assert.Equal(2, segments.Count(segment => segment.Widget is TestMeter));
    }

    [Fact]
    public async Task WhenTextIsGrouped_ThenABlockWithAValueStaysMarkup()
    {
        // Arrange
        var page = await AddPageAsync("Power {{ meter/Power | raw }} W.");

        // Act
        var segments = MarkdownMarkup.GetRenderSegments(page.Children.Values, groupsText: true);

        // Assert
        Assert.All(segments, segment => Assert.True(segment.Frames.IsDefault));
        Assert.Contains(segments, segment => segment.GetMarkup(null)?.Contains("Power 1234.5 W.", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task WhenAPageIsLoadedAgain_ThenItsChildrenAreAnotherDictionary()
    {
        // Arrange: a view keeps the segments of a page as long as it has the same dictionary.
        var fixture = await MarkdownPageFixture.CreateAsync();
        var page = await fixture.AddPageAsync("page.md", "First.");
        var children = page.Children;

        // Act
        await fixture.UpdatePageAsync(page, "Changed.");

        // Assert
        Assert.NotSame(children, page.Children);
        Assert.Equal("First.", Assert.IsType<HtmlSegment>(Assert.Single(children).Value).Html.Trim()[3..^4]);
    }
}
