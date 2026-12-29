using System.Collections.Immutable;
using System.Text;
using HomeBlaze.Storage.Internal;
using HomeBlaze.Storage.Internal.Templates;

namespace HomeBlaze.Storage.Tests.Templates;

public class MarkupTemplateReaderTests
{
    // In the markup of these tests, {} stands for the value of an expression. The result shows an element as <name ...> and
    // </>, unchanged markup as [markup] and a value as {index}.
    private static string? Read(string markup)
    {
        // The text of an expression is its index. It is never evaluated here, so it needs no page.
        var texts = markup.Split("{}");
        var frames = MarkupTemplateReader.Read(
            string.Join('\0', texts), [.. Enumerable.Range(0, texts.Length - 1).Select(index => new RenderExpression($"{index}", null!, null!))]);
        if (frames.IsDefault)
        {
            return null;
        }

        var result = new StringBuilder();
        for (var index = 0; index < frames.Length; index++)
        {
            var frame = frames[index];
            switch (frame.Kind)
            {
                case MarkupTemplateFrameKind.Markup:
                    result.Append('[').Append(frame.Name).Append(']');
                    break;
                case MarkupTemplateFrameKind.Value:
                    result.Append('{').Append(Assert.Single(frame.Parts).Expression!.Text).Append('}');
                    break;
                case MarkupTemplateFrameKind.OpenElement:
                    result.Append('<').Append(frame.Name);
                    while (frames[index + 1].Kind == MarkupTemplateFrameKind.Attribute)
                    {
                        var attribute = frames[++index];
                        result.Append(' ').Append(attribute.Name).Append("=\"");
                        foreach (var part in attribute.Parts)
                        {
                            result.Append(part.Text ?? $"{{{part.Expression!.Text}}}");
                        }

                        result.Append('"');
                    }

                    result.Append('>');
                    break;
                case MarkupTemplateFrameKind.CloseElement:
                    result.Append("</>");
                    break;
                default:
                    throw new InvalidOperationException($"Unexpected frame {frame.Kind}.");
            }
        }

        return result.ToString();
    }

    [Fact]
    public void WhenElementsAtTheTopHaveTheSameMarkup_ThenEachHasItsOwnKeyThatALaterReadRepeats()
    {
        // Act
        var before = GetKeys("<p>\0</p><p>\0</p>", "a", "a");
        var after = GetKeys("<div>\0</div><p>\0</p><p>\0</p>", "a", "a", "a");

        // Assert: the elements inside need no key, because a change inside replaces the element at the top.
        Assert.Equal(2, before.Distinct().Count());
        Assert.Equal(before, after[1..]);
        Assert.Null(Assert.Single(GetKeys("<div><b>\0</b></div>", "a")[1..]));
    }

    [Fact]
    public void WhenAnElementWithAnotherExpressionIsAddedBeforeAnEqualOne_ThenTheKeyStaysWithTheExpression()
    {
        // Act
        var before = GetKeys("<p title=\"\0\">\0</p>", "a", "b");
        var after = GetKeys("<p title=\"\0\">\0</p><p title=\"\0\">\0</p>", "a", "c", "a", "b");

        // Assert
        Assert.Equal(before[0], after[1]);
        Assert.NotEqual(before[0], after[0]);
    }

    private static object?[] GetKeys(string markup, params string[] expressions) =>
        [.. MarkupTemplateReader.Read(markup, [.. expressions.Select(text => new RenderExpression(text, null!, null!))])
            .Where(frame => frame.Kind == MarkupTemplateFrameKind.OpenElement).Select(frame => frame.Key)];

    [Theory]
    [InlineData("<p>Power {} W</p>\n", "<p>[Power ]{0}[ W]</>[\n]")]
    [InlineData("<p>{}{}</p>", "<p>{0}{1}</>")]
    [InlineData("{}", "{0}")]
    [InlineData("<p>a &lt; b &amp; {}</p>", "<p>[a &lt; b &amp; ]{0}</>")]
    [InlineData("<p>1 < 2 {}</p>", "<p>[1 < 2 ]{0}</>")]
    public void WhenAValueIsInText_ThenOnlyTheValueIsAFrameOfItsOwn(string markup, string expected)
    {
        // Act
        var frames = Read(markup);

        // Assert
        Assert.Equal(expected, frames);
    }

    [Theory]
    [InlineData("<div style=\"width:{}%;height:{}px\"></div>", "<div style=\"width:{0}%;height:{1}px\"></>")]
    [InlineData("<div class='a' id=b hidden title=\"{}\"></div>", "<div class=\"a\" id=\"b\" hidden=\"\" title=\"{0}\"></>")]
    [InlineData("<a href=\"?a=1&amp;b={}\">x</a>", "<a href=\"?a=1&b={0}\">[x]</>")]
    [InlineData("<div title=\"&#176;&deg;&#xB0;{}\"></div>", "<div title=\"°°°{0}\"></>")]
    [InlineData("<div title=\"a > b {}\"></div>", "<div title=\"a > b {0}\"></>")]
    public void WhenAValueIsInAnAttribute_ThenTheAttributeIsJoinedFromItsParts(string markup, string expected)
    {
        // Act
        var frames = Read(markup);

        // Assert
        Assert.Equal(expected, frames);
    }

    [Theory]
    [InlineData("<div><p class=\"a\">x</p>\n<ul><li>y</li></ul>{}<b>z</b></div>", "<div>[<p class=\"a\">x</p>\n<ul><li>y</li></ul>]{0}[<b>z</b>]</>")]
    [InlineData("<div><!-- <b> note --><br/>{}<img src=\"a.png\" alt=\"\"></div>", "<div>[<!-- <b> note --><br/>]{0}[<img src=\"a.png\" alt=\"\">]</>")]
    [InlineData("<div><style>.a > .b { color: red }</style>{}</div>", "<div>[<style>.a > .b { color: red }</style>]{0}</>")]
    [InlineData("<div><pre class=\"mermaid\">graph TD\nA --&gt; B</pre>{}</div>", "<div>[<pre class=\"mermaid\">graph TD\nA --&gt; B</pre>]{0}</>")]
    [InlineData("<div><video src=\"a.mp4\" controls></video><my-element></my-element>{}</div>", "<div>[<video src=\"a.mp4\" controls></video><my-element></my-element>]{0}</>")]
    public void WhenElementsHaveNoValue_ThenTheyStayMarkupAsWritten(string markup, string expected)
    {
        // Act
        var frames = Read(markup);

        // Assert
        Assert.Equal(expected, frames);
    }

    [Theory]
    [InlineData(
        "<svg viewBox=\"0 0 9 9\" xmlns=\"http://www.w3.org/2000/svg\"><defs><linearGradient id=\"g\"/></defs><rect width=\"{}\"/><text>{}</text></svg>",
        "<svg viewBox=\"0 0 9 9\" xmlns=\"http://www.w3.org/2000/svg\">[<defs><linearGradient id=\"g\"/></defs>]<rect width=\"{0}\"></><text>{1}</></>")]
    [InlineData(
        "<svg><foreignObject><div><p>{}</p></div></foreignObject></svg>",
        "<svg><foreignObject><div><p>{0}</></></></>")]
    [InlineData(
        "<svg><radialGradient><stop offset=\"{}\"/></radialGradient></svg>",
        "<svg><radialGradient><stop offset=\"{0}\"></></></>")]
    [InlineData("<svg><g><title>{} W</title></g></svg>", "<svg><g><title>{0}[ W]</></></>")]
    [InlineData("<p>x <svg><foreignObject><div>{}</div></foreignObject></svg></p>", "<p>[x ]<svg><foreignObject><div>{0}</></></></>")]
    public void WhenAValueIsInSvg_ThenItsElementsAreRead(string markup, string expected)
    {
        // Act
        var frames = Read(markup);

        // Assert
        Assert.Equal(expected, frames);
    }

    [Fact]
    public void WhenAValueIsInATable_ThenItsRowsAndCellsAreRead()
    {
        // Act
        var frames = Read("<table>\n<thead>\n<tr>\n<th>A</th>\n</tr>\n</thead>\n<tbody>\n<tr>\n<td>{}</td>\n</tr>\n</tbody>\n</table>");

        // Assert
        Assert.Equal("<table>[\n<thead>\n<tr>\n<th>A</th>\n</tr>\n</thead>\n]<tbody>[\n]<tr>[\n]<td>{0}</>[\n]</>[\n]</>[\n]</>", frames);
    }

    [Theory]

    // Not closed, closed in another order, or closed by the browser.
    [InlineData("<div>{}")]
    [InlineData("<div>{}</div></div>")]
    [InlineData("<b><i>{}</b></i>")]
    [InlineData("<ul><li>{}<li>b</ul>")]
    [InlineData("<div/>{}")]
    [InlineData("<div>{}</div")]
    [InlineData("<div title=\"{}></div>")]
    [InlineData("<div>{}</br></div>")]

    // Moved or closed by the browser because of what it stands in.
    [InlineData("<p>{}<div>a</div></p>")]
    [InlineData("<p><span><ul><li>{}</li></ul></span></p>")]
    [InlineData("<table><tr><td>{}</td></tr></table>")]
    [InlineData("<table><tbody>{}<tr><td>a</td></tr></tbody></table>")]
    [InlineData("<table><tbody>a<tr><td>{}</td></tr></tbody></table>")]
    [InlineData("<table><tbody><tr><div>{}</div></tr></tbody></table>")]
    [InlineData("<div>{}<tr><td>a</td></tr></div>")]
    [InlineData("<div><li>{}</li></div>")]
    [InlineData("<a href=\"b\">{}<b><a href=\"c\">d</a></b></a>")]
    [InlineData("<h2>{}<h3>a</h3></h2>")]
    [InlineData("<svg><div>{}</div></svg>")]
    [InlineData("<svg><title><b>{}</b></title></svg>")]
    [InlineData("<svg><title>{}<b>a</b></title></svg>")]

    // A value where it is not text or a quoted attribute value.
    [InlineData("<{}>a</{}>")]
    [InlineData("<h{}>a</h1>")]
    [InlineData("<div {}>a</div>")]
    [InlineData("<div {}=\"a\">a</div>")]
    [InlineData("<div data-{}=\"a\">a</div>")]
    [InlineData("<div title={}>a</div>")]
    [InlineData("<div title=\"a\"{}>a</div>")]
    [InlineData("<div><!-- {} --></div>")]
    [InlineData("<div><style>.a { width: {}px }</style></div>")]
    [InlineData("<div>&{}</div>")]
    [InlineData("<div>&am{}</div>")]

    // Attributes that a browser or Blazor treats in another way.
    [InlineData("<div title=\"a\" TITLE=\"{}\"></div>")]
    [InlineData("<div title=\"a\"id=\"{}\"></div>")]
    [InlineData("<div onclick=\"a({})\"></div>")]
    [InlineData("<div onclick=\"a()\">{}</div>")]
    [InlineData("<div is=\"a\">{}</div>")]
    [InlineData("<div @click=\"a\">{}</div>")]
    [InlineData("<div 1a=\"b\">{}</div>")]
    [InlineData("<div class=\"a\" ;>{}</div>")]
    [InlineData("<div __internal_a=\"b\">{}</div>")]
    [InlineData("<svg><use xlink:href=\"{}\"/></svg>")]
    [InlineData("<div title=\"&unknown; {}\"></div>")]
    [InlineData("<div title=\"a & {}\"></div>")]
    [InlineData("<div title=\"&#128; {}\"></div>")]
    [InlineData("<div title=\"&copy 2024 &amp; {}\"></div>")]
    [InlineData("<div title=\"20 &#176 C &amp; {}\"></div>")]
    [InlineData("<div title=\"Fish & Chips &#150; {}\"></div>")]
    [InlineData("<div title=\"&lang; {}\"></div>")]
    [InlineData("<div title=\"&#+65; {}\"></div>")]
    [InlineData("<div title=\"&# 65; {}\"></div>")]
    [InlineData("<div title=\"&#xD800; {}\"></div>")]

    // Names that a browser corrects only while it reads markup.
    [InlineData("<svg viewbox=\"0 0 9 9\">{}</svg>")]
    [InlineData("<svg WIDTH=\"9\">{}</svg>")]
    [InlineData("<svg><lineargradient id=\"{}\"/></svg>")]
    [InlineData("<DIV>{}</DIV>")]

    // Elements whose content or state belongs to the browser or to a script.
    [InlineData("<img src=\"{}\">")]
    [InlineData("<pre class=\"mermaid\">A --&gt; {}</pre>")]
    [InlineData("<pre>\n{}</pre>")]
    [InlineData("<input value=\"{}\">")]
    [InlineData("<select><option>{}</option></select>")]
    [InlineData("<textarea>{}</textarea>")]
    [InlineData("<button>{}</button>")]
    [InlineData("<div><script>a()</script>{}</div>")]
    [InlineData("<iframe src=\"{}\"></iframe>")]
    [InlineData("<my-element title=\"{}\"></my-element>")]
    [InlineData("<unknown>{}</unknown>")]
    [InlineData("<div><unknown></unknown>{}</div>")]

    // Markup that a browser reads as a comment.
    [InlineData("<div><!DOCTYPE html>{}</div>")]
    [InlineData("<div><?xml?>{}</div>")]
    [InlineData("<div><!--> {} --></div>")]
    [InlineData("<div><!-- a --!> b -->{}</div>")]
    [InlineData("<div></ a>{}</div>")]
    public void WhenABrowserWouldNotBuildTheMarkupAsWritten_ThenThereIsNoTemplate(string markup)
    {
        // Act
        var frames = Read(markup);

        // Assert
        Assert.Null(frames);
    }

    [Fact]
    public void WhenElementsAreNestedVeryDeep_ThenThereIsNoTemplate()
    {
        // Arrange: a browser stops nesting at 512 elements.
        var markup = string.Concat(Enumerable.Repeat("<div>", 600)) + "{}" + string.Concat(Enumerable.Repeat("</div>", 600));

        // Act
        var frames = Read(markup);

        // Assert
        Assert.Null(frames);
    }
}
