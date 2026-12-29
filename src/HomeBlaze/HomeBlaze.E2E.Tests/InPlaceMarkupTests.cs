using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.E2E.Tests.Infrastructure;
using HomeBlaze.E2E.Tests.Models;
using HomeBlaze.Storage.Files;
using HomeBlaze.Storage.Internal;
using Microsoft.Playwright;

namespace HomeBlaze.E2E.Tests;

/// <summary>
/// The markup of a page with values changes in place: a changed value changes the text or the attribute that shows it, and
/// the elements around it stay. The page looks the same as when each block is one markup string, which it is where the
/// markup cannot be read.
/// </summary>
[Collection(nameof(PlaywrightCollection))]
[Trait("Category", "Integration")]
public class InPlaceMarkupTests
{
    private const int Timeout = 30000;

    // The page that these tests overwrite.
    private const string PageName = "InPlace.md";

    // Replaced by the absolute path of the subject that a test changes.
    private const string PathPlaceholder = "$P";

    private const string AnimatedPicture =
        "<style>@keyframes spin { to { opacity: 0.5 } }</style>\n\n" +
        "<div class=\"picture\"><svg viewBox=\"0 0 100 20\" width=\"200\">" +
        "<g style=\"animation: spin 60s linear infinite\"><rect width=\"{{ $P/Level | raw }}\" height=\"20\" /></g>" +
        "<text>{{ $P/Text }}</text></svg></div>\n";

    private readonly PlaywrightFixture _fixture;
    private string _path = string.Empty;

    public InPlaceMarkupTests(PlaywrightFixture fixture)
    {
        _fixture = fixture;
    }

    [Theory]
    [InlineData("Text **bold {{ $P/Text }}** and `code`, [a link]({{ $P/Text }}) &amp; &copy; more.\n")]
    [InlineData("## Heading {{ $P/Text }}\n\n- One {{ $P/Level }}\n- Two\n  - Three {{ $P/Text }}\n\n1. {{ $P/Text }}\n")]
    [InlineData("| A | B |\n|:--|--:|\n| {{ $P/Text }} | b |\n| c | <b>{{ $P/Level }}</b> |\n")]
    [InlineData("> Quote {{ $P/Text }}\n>\n> Second.\n")]
    [InlineData("<div class='a' hidden data-x=y title=\"&lt;{{ $P/Text }}&gt; &quot;&#176;\"><p>Static</p>\n<!-- note --><br>{{ $P/Text }}</div>\n")]
    [InlineData("<table>\n<colgroup><col></colgroup>\n<thead><tr><th>A</th></tr></thead>\n<tbody>\n<tr><td>{{ $P/Text }}</td><td>x</td></tr>\n<tr><td>y</td></tr>\n</tbody>\n</table>\n")]
    [InlineData("<dl><dt>{{ $P/Text }}</dt><dd>x</dd></dl>\n")]
    [InlineData(
        "<svg viewBox=\"0 0 100 20\" preserveAspectRatio=\"none\" xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\">" +
        "<defs><linearGradient id=\"g\"><stop offset=\"0\" stop-color=\"red\"/></linearGradient><path id=\"p\" d=\"M0 0\"/></defs>" +
        "<g transform=\"translate({{ $P/Level | raw }} 0)\"><use xlink:href=\"#p\"/><title>T {{ $P/Text }}</title><text x=\"1\">{{ $P/Text }}<tspan>s</tspan></text></g>" +
        "<linearGradient gradientUnits=\"userSpaceOnUse\" x1=\"{{ $P/Level | raw }}\"/>" +
        "<foreignObject width=\"{{ $P/Level | raw }}\" height=\"9\"><div><p>In {{ $P/Text }}</p></div></foreignObject></svg>\n")]
    [InlineData(AnimatedPicture)]
    public async Task WhenABlockHasValues_ThenTheBrowserBuildsWhatItsMarkupBuilds(string content)
    {
        // Arrange: the value has characters that markup has to encode.
        var (_, page) = await OpenPageAsync(content, live => (live.Text, live.Level) = ("a <b> & \"c\"", 42));
        var file = (MarkdownFile)_fixture.GetDemoFolder().Children[PageName];
        var segments = MarkdownMarkup.GetRenderSegments(file.Children);
        Assert.Contains(segments, segment => !segment.Frames.IsDefault);
        var markups = segments.Select(segment => segment.GetMarkup(null, FixedPermissions.Unrestricted)!).ToArray();

        // Act
        var result = await page.EvaluateAsync<string[]>(
            """
            markups => {
                const container = document.createElement('div');
                for (const markup of markups) {
                    const template = document.createElement('template');
                    template.innerHTML = markup;
                    container.append(template.content);
                }

                const describe = (node, depth) => {
                    const indent = ' '.repeat(depth);
                    if (node.nodeType !== Node.ELEMENT_NODE) {
                        return indent + node.nodeName + ' ' + JSON.stringify(node.data) + '\n';
                    }

                    const attributes = Array.from(node.attributes, attribute => `${attribute.name}=${JSON.stringify(attribute.value)}`);
                    return `${indent}${node.namespaceURI} ${node.localName} ${attributes.join(' ')}\n` +
                        Array.from(node.childNodes, child => describe(child, depth + 1)).join('');
                };

                const read = root => {
                    const copy = root.cloneNode(true);

                    // The comments that Blazor keeps as the places of markup.
                    const comments = document.createTreeWalker(copy, NodeFilter.SHOW_COMMENT);
                    const markers = [];
                    while (comments.nextNode()) {
                        if (comments.currentNode.data === '!') {
                            markers.push(comments.currentNode);
                        }
                    }

                    markers.forEach(marker => marker.remove());
                    copy.normalize();
                    return Array.from(copy.childNodes, child => describe(child, 0)).join('');
                };

                return [read(container), read(document.querySelector('.markdown-content'))];
            }
            """,
            markups);

        // Assert
        Assert.Contains("a <b> &", result[0].Replace("\\\"", "\"", StringComparison.Ordinal));
        Assert.Equal(result[0], result[1]);
    }

    [Fact]
    public async Task WhenAValueChanges_ThenItsElementsStayAndTheirAnimationRunsOn()
    {
        // Arrange
        var (subject, page) = await OpenPageAsync(AnimatedPicture, live => (live.Text, live.Level) = ("Before", 10));
        var picture = page.Locator(".picture");
        await Assertions.Expect(picture).ToContainTextAsync("Before", new() { Timeout = Timeout });
        await picture.EvaluateAsync(
            """
            async element => {
                const animation = element.querySelector('g').getAnimations()[0];
                await animation.ready;
                window.kept = { rect: element.querySelector('rect'), animation };
            }
            """);

        // Act
        subject.Level = 60;
        await Assertions.Expect(picture.Locator("rect")).ToHaveAttributeAsync("width", "60", new() { Timeout = Timeout });
        subject.Text = "After";
        await Assertions.Expect(picture).ToContainTextAsync("After", new() { Timeout = Timeout });

        // Assert
        Assert.True(await picture.EvaluateAsync<bool>("element => element.querySelector('rect') === window.kept.rect"));
        Assert.True(await picture.EvaluateAsync<bool>("element => element.querySelector('g').getAnimations()[0] === window.kept.animation"));
    }

    [Fact]
    public async Task WhenAValueInOpenDetailsChanges_ThenTheyStayOpen()
    {
        // Arrange
        var content = "<details><summary>More</summary><p>Now {{ $P/Text }}</p></details>\n";
        var (subject, page) = await OpenPageAsync(content, live => live.Text = "Before");
        var details = page.Locator(".markdown-content details");
        await details.Locator("summary").ClickAsync();
        await Assertions.Expect(details.GetByText("Now Before")).ToBeVisibleAsync(new() { Timeout = Timeout });

        // Act
        subject.Text = "After";

        // Assert
        await Assertions.Expect(details.GetByText("Now After")).ToBeVisibleAsync(new() { Timeout = Timeout });
    }

    [Fact]
    public async Task WhenAValueBecomesEmptyAndIsFilledAgain_ThenItsTextAndAttributeFollow()
    {
        // Arrange
        var content = "<div id=\"live\" title=\"{{ $P/Text }}\">[{{ $P/Text }}]</div>\n";
        var (subject, page) = await OpenPageAsync(content, live => live.Text = null);
        var element = page.Locator("#live");
        await Assertions.Expect(element).ToHaveTextAsync("[]", new() { Timeout = Timeout });

        // Act & Assert
        foreach (var text in new[] { "First", null, "Second", string.Empty, "Third" })
        {
            subject.Text = text;
            await Assertions.Expect(element).ToHaveTextAsync($"[{text}]", new() { Timeout = Timeout });
            await Assertions.Expect(element).ToHaveAttributeAsync("title", text ?? string.Empty, new() { Timeout = Timeout });
        }
    }

    [Theory]
    [InlineData("<pre class=\"mermaid\">graph TD\nA[{{ $P/Text }}] --&gt; B</pre>\n")]
    [InlineData("<img alt=\"{{ $P/Text }}\" src=\"images/sample.png\"> <b>{{ $P/Text }}</b>\n")]
    [InlineData("<div><unknown>{{ $P/Text }}</unknown></div>\n")]
    public async Task WhenABlockCannotChangeInPlace_ThenItShowsEveryChange(string content)
    {
        // Arrange
        var (subject, page) = await OpenPageAsync(content, live => live.Text = "First");
        var markdown = page.Locator(".markdown-content");
        await Assertions.Expect(markdown).ToContainTextAsync("First", new() { Timeout = Timeout });

        // Act & Assert
        subject.Text = "Second";
        await Assertions.Expect(markdown).ToContainTextAsync("Second", new() { Timeout = Timeout });
        subject.Text = "Third";
        await Assertions.Expect(markdown).ToContainTextAsync("Third", new() { Timeout = Timeout });
        await Assertions.Expect(markdown).Not.ToContainTextAsync("Second");
    }

    [Fact]
    public async Task WhenAValueNextToADiagramChanges_ThenTheDiagramStaysDrawn()
    {
        // Arrange
        var content = "<div id=\"live\"><pre class=\"mermaid\">graph TD\nA[Tank] --&gt; B</pre><b>{{ $P/Text }}</b></div>\n";
        var (subject, page) = await OpenPageAsync(content, live => live.Text = "Before");
        var diagram = page.Locator("#live pre.mermaid");
        await Assertions.Expect(diagram).ToHaveAttributeAsync("data-mermaid-state", "done", new() { Timeout = Timeout });
        await diagram.EvaluateAsync("element => window.kept = element.querySelector('svg')");

        // Act
        subject.Text = "After";
        await Assertions.Expect(page.Locator("#live b")).ToHaveTextAsync("After", new() { Timeout = Timeout });

        // Assert
        Assert.True(await diagram.EvaluateAsync<bool>("element => element.querySelector('svg') === window.kept"));
    }

    [Fact]
    public async Task WhenBlocksStandBetweenAndInsideWidgets_ThenAllOfThemShowEveryChange()
    {
        // Arrange
        var content =
            "Above {{ $P/Text }}\n\n" +
            ":: HomeBlaze.Components.Card Title=\"Card\"\n<div class=\"inside\">Inside {{ $P/Text }}</div>\n\n" +
            "::: HomeBlaze.Components.ValueTile Path=$P/Text Label=\"Tile\"\n:::\n\nAfter the tile {{ $P/Text }}\n::\n\n" +
            "<p class=\"below\">Below {{ $P/Text }}</p>\n";
        var (subject, page) = await OpenPageAsync(content, live => live.Text = "Zero");
        var markdown = page.Locator(".markdown-content").First;

        foreach (var text in new[] { "One", "Two" })
        {
            // Act
            subject.Text = text;

            // Assert
            await Assertions.Expect(markdown.GetByText($"Above {text}")).ToBeVisibleAsync(new() { Timeout = Timeout });
            await Assertions.Expect(markdown.Locator(".card-widget .inside")).ToHaveTextAsync($"Inside {text}", new() { Timeout = Timeout });
            await Assertions.Expect(markdown.Locator(".card-widget").GetByText($"After the tile {text}")).ToBeVisibleAsync(new() { Timeout = Timeout });
            await Assertions.Expect(markdown.GetByTestId("value-text")).ToContainTextAsync(text, new() { Timeout = Timeout });
            await Assertions.Expect(markdown.Locator(".below")).ToHaveTextAsync($"Below {text}", new() { Timeout = Timeout });
        }
    }

    [Fact]
    public async Task WhenThePageIsReloadedWhileItIsOpen_ThenItShowsTheNewMarkupAndEveryChangeAfterwards()
    {
        // Arrange
        var (subject, page) = await OpenPageAsync("<div class=\"a\"><b>One {{ $P/Text }}</b></div>\n", live => live.Text = "Before");
        var markdown = page.Locator(".markdown-content");
        await Assertions.Expect(markdown.Locator(".a b")).ToHaveTextAsync("One Before", new() { Timeout = Timeout });

        // Act & Assert: another element around the same expression, and a block before it.
        await WritePageAsync("New paragraph {{ $P/Level }}.\n\n<div class=\"b\" title=\"{{ $P/Text }}\"><i>x</i> Two {{ $P/Text }}</div>\n");
        await Assertions.Expect(markdown.Locator(".b")).ToHaveTextAsync("x Two Before", new() { Timeout = Timeout });
        await Assertions.Expect(markdown.Locator(".a")).ToHaveCountAsync(0);
        subject.Text = "After";
        subject.Level = 7;
        await Assertions.Expect(markdown.Locator(".b")).ToHaveTextAsync("x Two After", new() { Timeout = Timeout });
        await Assertions.Expect(markdown.Locator(".b")).ToHaveAttributeAsync("title", "After", new() { Timeout = Timeout });
        await Assertions.Expect(markdown.GetByText("New paragraph 7.")).ToBeVisibleAsync(new() { Timeout = Timeout });

        // Act & Assert: from a template to one markup string and back.
        await WritePageAsync("<div class=\"c\"><unknown>Three {{ $P/Text }}</unknown></div>\n");
        await Assertions.Expect(markdown.Locator(".c")).ToHaveTextAsync("Three After", new() { Timeout = Timeout });
        await WritePageAsync("<div class=\"d\">Four {{ $P/Text }}</div>\n");
        subject.Text = "Last";
        await Assertions.Expect(markdown.Locator(".d")).ToHaveTextAsync("Four Last", new() { Timeout = Timeout });
        await Assertions.Expect(markdown.Locator(".c")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task WhenAReloadInsertsABlockBeforeOpenDetails_ThenOnlyTheyStayOpen()
    {
        // Arrange
        const string one = "<details id=\"one\"><summary>One</summary><p>{{ $P/Text }}</p></details>\n";
        var (_, page) = await OpenPageAsync(one, live => live.Text = "Value");
        var markdown = page.Locator(".markdown-content");
        await markdown.Locator("#one summary").ClickAsync();
        await Assertions.Expect(markdown.Locator("#one")).ToHaveAttributeAsync("open", string.Empty, new() { Timeout = Timeout });

        // Act & Assert: a block after them leaves them alone.
        await WritePageAsync(one + "\nBelow {{ $P/Text }}.\n");
        await Assertions.Expect(markdown.GetByText("Below Value.")).ToBeVisibleAsync(new() { Timeout = Timeout });
        await Assertions.Expect(markdown.Locator("#one")).ToHaveAttributeAsync("open", string.Empty, new() { Timeout = Timeout });

        // Act & Assert: a block before them does not take over their state.
        await WritePageAsync("<details id=\"new\"><summary>New</summary><p>{{ $P/Text }}</p></details>\n\n" + one);
        await Assertions.Expect(markdown.Locator("#new")).ToHaveCountAsync(1, new() { Timeout = Timeout });
        await Assertions.Expect(markdown.Locator("#new")).Not.ToHaveAttributeAsync("open", string.Empty, new() { Timeout = Timeout });
        await Assertions.Expect(markdown.Locator("#one")).ToHaveAttributeAsync("open", string.Empty, new() { Timeout = Timeout });
    }

    [Fact]
    public async Task WhenTheTimeZoneOfTheViewerResolvesAfterTheFirstRender_ThenADateIsShownInIt()
    {
        // Arrange & Act: dates are shown as a placeholder until the browser has told its time zone. No server runs in this one,
        // which is 8 hours and 45 minutes ahead. A browser reports some zones by an old name that not every server knows, not this one.
        var (_, page) = await OpenPageAsync(
            "<div id=\"live\">Since {{ $P/Since }}</div>\n",
            live => live.Since = new DateTimeOffset(2031, 5, 6, 7, 8, 9, TimeSpan.Zero),
            new() { TimezoneId = "Australia/Eucla" });

        // Assert
        await Assertions.Expect(page.Locator("#live")).ToContainTextAsync(":53", new() { Timeout = Timeout });
    }

    private Task WritePageAsync(string content) =>
        _fixture.WriteDemoPageAsync(PageName, "---\ntitle: In Place\n---\n\n" + content.Replace(PathPlaceholder, _path, StringComparison.Ordinal));

    private async Task<(LiveValuesSubject Subject, IPage Page)> OpenPageAsync(
        string content, Action<LiveValuesSubject> initialize, BrowserNewContextOptions? contextOptions = null)
    {
        var (name, subject) = await _fixture.AddSubjectToRootAsync<LiveValuesSubject>();
        initialize(subject);
        _path = "/" + name;
        await WritePageAsync(content);

        var page = await _fixture.CreatePageAsync(contextOptions);
        await page.GotoAsync($"{_fixture.ServerAddress}pages/Demo/{PageName}");
        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);

        // A change before the circuit is connected would be picked up by its first render, which proves nothing.
        await page.WaitUntilInteractiveAsync();
        return (subject, page);
    }
}
