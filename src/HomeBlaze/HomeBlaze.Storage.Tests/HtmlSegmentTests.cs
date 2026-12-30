using System.Collections.Immutable;
using HomeBlaze.Storage.Internal;

namespace HomeBlaze.Storage.Tests;

public class HtmlSegmentTests
{
    [Fact]
    public void WhenTheHtmlHasNoBlockStarts_ThenItIsOneBlockOfTheSameString()
    {
        // Arrange
        var html = "<p>A</p>\n";

        // Act
        var segment = new HtmlSegment(html);

        // Assert
        Assert.Same(html, Assert.Single(segment.Blocks));
        Assert.Same(html, segment.Html);
        Assert.False(segment.StartsWithBlock);
        Assert.False(segment.EndsWithBlock);
    }

    [Fact]
    public void WhenBlocksStartAtTheStartAndTheEnd_ThenTheBlockIsTheSameStringAndNoEmptyBlockIsKept()
    {
        // Arrange
        var html = "<p>A</p>\n";

        // Act
        var segment = new HtmlSegment(html, [0, html.Length]);

        // Assert
        Assert.Same(html, Assert.Single(segment.Blocks));
        Assert.True(segment.StartsWithBlock);
        Assert.True(segment.EndsWithBlock);
    }

    [Fact]
    public void WhenABlockStartsInside_ThenTheHtmlIsCutThere()
    {
        // Act
        var segment = new HtmlSegment("<p>A</p>\n<p>B</p>\n", [9]);

        // Assert
        Assert.Equal(["<p>A</p>\n", "<p>B</p>\n"], segment.Blocks.ToArray());
        Assert.Equal("<p>A</p>\n<p>B</p>\n", segment.Html);
        Assert.False(segment.StartsWithBlock);
        Assert.False(segment.EndsWithBlock);
    }

    [Fact]
    public void WhenContentIsCompared_ThenItIsTheSameExactlyWhenANewSegmentWouldBe()
    {
        // Arrange
        var contents = new (string Html, ImmutableArray<int> BlockStarts, HtmlSegmentStart Start, string? Kind)[]
        {
            ("", default, HtmlSegmentStart.None, null),
            ("", [0], HtmlSegmentStart.None, null),
            ("<p>A</p>", default, HtmlSegmentStart.None, null),
            ("<p>A</p>", [], HtmlSegmentStart.None, null),
            ("<p>A</p>", [0], HtmlSegmentStart.None, null),
            ("<p>A</p>", [8], HtmlSegmentStart.None, null),
            ("<p>A</p>", [0, 8], HtmlSegmentStart.None, null),
            ("<p>A</p>", [0], HtmlSegmentStart.Text, null),
            ("<p>A</p>", [0], HtmlSegmentStart.Source, "HTML"),
            ("<p>A</p>", [0], HtmlSegmentStart.Source, "Style"),
            ("<p>B</p>", [0], HtmlSegmentStart.None, null),
            ("<p>A</p><p>B</p>", default, HtmlSegmentStart.None, null),
            ("<p>A</p><p>B</p>", [0], HtmlSegmentStart.None, null),
            ("<p>A</p><p>B</p>", [8], HtmlSegmentStart.None, null),
            ("<p>A</p><p>B</p>", [0, 8], HtmlSegmentStart.None, null),
            ("<p>A</p><p>B</p>", [0, 8, 8], HtmlSegmentStart.None, null),
            ("<p>A</p><p>B</p>", [0, 9], HtmlSegmentStart.None, null),
            ("<p>A</p><p>B</p>", [0, 8, 16], HtmlSegmentStart.None, null)
        };

        foreach (var first in contents)
        {
            var segment = new HtmlSegment(first.Html, first.BlockStarts, first.Start, first.Kind);
            foreach (var second in contents)
            {
                var other = new HtmlSegment(second.Html, second.BlockStarts, second.Start, second.Kind);

                // Act
                var isSame = segment.HasSameContent(second.Html, second.BlockStarts, second.Start, second.Kind);

                // Assert
                var isExpected =
                    (segment.Start, segment.Kind, segment.StartsWithBlock, segment.EndsWithBlock) ==
                    (other.Start, other.Kind, other.StartsWithBlock, other.EndsWithBlock) &&
                    segment.Blocks.SequenceEqual(other.Blocks);
                Assert.True(isExpected == isSame, $"{first} and {second}");
            }
        }
    }
}
