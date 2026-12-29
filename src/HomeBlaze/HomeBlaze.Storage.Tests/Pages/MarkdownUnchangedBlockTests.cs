using System.Runtime.CompilerServices;
using HomeBlaze.Abstractions;
using HomeBlaze.Storage.Files;
using HomeBlaze.Storage.Internal;
using HomeBlaze.Storage.Pages;
using HomeBlaze.Storage.Tests.RecreateOnChange;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking.Lifecycle;
using static HomeBlaze.Storage.Tests.Pages.TestTypeNames;

namespace HomeBlaze.Storage.Tests.Pages;

/// <summary>
/// A reload keeps a block whose text did not change since it was last applied in full, with the subjects of the
/// blocks inside it, and gives them to the blocks of the new parse.
/// </summary>
public class MarkdownUnchangedBlockTests
{
    private const string CallbackType = $"{Namespace}.TestCallback";

    [Fact]
    public async Task WhenABlockIsInsertedAboveAnUnchangedBlockWithInnerBlocks_ThenItsInnerSubjectsMoveToTheirNewBlockIndexes()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var board =
            $":: {BoardType}#board Columns=2\n::: Tile#first Position=1\n:::\n" +
            $"::: Tile Position=2\n:::: {LeafType}#inner Count=1\n::::\n:::\n::\n";
        var page = await fixture.AddPageAsync("page.md", board);
        var testBoard = Assert.IsType<TestBoard>(page.GetBlockSubject(0));
        var (first, second) = (testBoard.Tiles[0], testBoard.Tiles[1]);
        var inner = Assert.IsType<TestLeaf>(page.GetBlockSubject(3));
        var unsaved = new TestTile { Position = 9 };
        testBoard.Tiles = [first, second, unsaved];

        // Act
        await fixture.UpdatePageAsync(page, $":: {LeafType}#top Count=1\n::\n\n{board}");

        // Assert: the tile without a block shows that the board was kept and not applied again.
        var scope = (IPathScope)page;
        Assert.Equal(1, Assert.IsType<TestLeaf>(page.GetBlockSubject(0)).Count);
        Assert.Same(testBoard, page.GetBlockSubject(1));
        Assert.Equal([first, second, unsaved], testBoard.Tiles);
        Assert.Same(first, page.GetBlockSubject(2));
        Assert.Same(second, page.GetBlockSubject(3));
        Assert.Same(inner, page.GetBlockSubject(4));
        Assert.Same(first, scope.TryGetNamedSubject("first"));
        Assert.Same(inner, scope.TryGetNamedSubject("inner"));
    }

    [Fact]
    public async Task WhenABlockThatAReloadMovedIsStillUnchangedInTheNextOne_ThenItIsKeptAgain()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var board = $":: {BoardType}#board Columns=2\n::: Tile Position=1\n:::\n::\n";
        var page = await fixture.AddPageAsync("page.md", board);
        var testBoard = Assert.IsType<TestBoard>(page.GetBlockSubject(0));
        var unsaved = new TestTile { Position = 9 };
        testBoard.Tiles = [testBoard.Tiles[0], unsaved];
        await fixture.UpdatePageAsync(page, $"A text above\n\n{board}");

        // Act
        await fixture.UpdatePageAsync(page, $"Another text above\n\n{board}");

        // Assert: the tile without a block shows that the board was kept and not applied again.
        Assert.Same(testBoard, page.GetBlockSubject(0));
        Assert.Contains(unsaved, testBoard.Tiles);
    }

    [Fact]
    public async Task WhenABlockAndTheOneInsideItAreKeptByAReload_ThenTheTextOfTheEarlierVersionIsCollected()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var kept = $":: {BoardType} Columns=2\n::: Tile Position=1\n:::\n::\n\n";
        var page = await fixture.AddPageAsync("page.md", $"{kept}First version\n");
        var board = Assert.IsType<TestBoard>(page.GetBlockSubject(0));
        var tile = Assert.Single(board.Tiles);
        var earlierText = GetContentReference(page);

        // Act
        await fixture.UpdatePageAsync(page, $"{kept}Second version\n");

        // Assert
        Assert.Same(board, page.GetBlockSubject(0));
        Assert.Same(tile, Assert.Single(board.Tiles));
        await AsyncTestHelpers.WaitUntilAsync(() =>
        {
            GC.Collect();
            return !earlierText.IsAlive;
        });

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference GetContentReference(MarkdownFile page) => new(page.Content);
    }

    [Fact]
    public async Task WhenABlockAboveTakesTheNameOfABlockInsideAnUnchangedBlock_ThenTheUnchangedBlockIsAppliedAgainAndShowsTheError()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var board = $":: {BoardType}#board Columns=2\n::: Tile#tile Position=1\n:::\n::\n";
        var page = await fixture.AddPageAsync("page.md", board);
        Assert.IsType<TestTile>(((IPathScope)page).TryGetNamedSubject("tile"));

        // Act
        await fixture.UpdatePageAsync(page, $":: {LeafType}#tile Count=1\n::\n\n{board}");

        // Assert
        var leaf = Assert.IsType<TestLeaf>(page.Children["tile"]);
        Assert.Same(leaf, ((IPathScope)page).TryGetNamedSubject("tile"));
        Assert.Same(leaf, page.GetBlockSubject(0));
        Assert.Null(page.GetBlockSubject(1));
        Assert.Null(page.GetBlockSubject(2));
        Assert.False(page.Children.ContainsKey("board"));
        Assert.Equal(["The name 'tile' is used twice on this page."], PageErrorBoxes.FindMessages(page));
    }

    [Fact]
    public async Task WhenTheFirstOfTwoIdenticalUnnamedBlocksIsDeletedInTheFile_ThenTheRemainingBlockHasOneBoardWithItsOwnTiles()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var board = $":: {BoardType} Columns=2\n::: Tile Position=1\n:::\n::\n";
        var page = await fixture.AddPageAsync("page.md", $"intro\n\n{board}\n{board}");
        var firstBoard = Assert.IsType<TestBoard>(page.GetBlockSubject(0));
        var secondBoard = Assert.IsType<TestBoard>(page.GetBlockSubject(2));

        // Act
        await fixture.UpdatePageAsync(page, $"intro\n\n{board}");

        // Assert: the remaining block takes the key, and with it the subject, of the first block.
        var remaining = Assert.IsType<TestBoard>(Assert.Single(page.Children.Values.OfType<TestBoard>()));
        Assert.Same(firstBoard, remaining);
        Assert.Same(remaining, page.GetBlockSubject(0));
        Assert.Same(remaining.Tiles.Single(), page.GetBlockSubject(1));
        Assert.Null(page.GetBlockSubject(2));
        Assert.DoesNotContain(secondBoard.Tiles.Single(), new[] { page.GetBlockSubject(0), page.GetBlockSubject(1) });
    }

    [Fact]
    public async Task WhenTheWriteOfATopLevelBlockIsRefused_ThenOnlyThatBlockIsReadAgainAndTheUnsavedValueOfAnotherBlockIsKept()
    {
        // Arrange: the swapped tiles stand in another order than their blocks, which refuses the write.
        var fixture = await MarkdownPageFixture.CreateAsync();
        var page = await fixture.AddPageAsync(
            "page.md",
            $":: {LeafType}#leaf Count=1\n::\n\n" +
            $":: {BoardType}#board Columns=2\n::: Tile Position=1\n:::\n::: Tile Position=2\n:::\n::\n");
        var leaf = Assert.IsType<TestLeaf>(page.Children["leaf"]);
        var board = Assert.IsType<TestBoard>(page.Children["board"]);
        leaf.Count = 5;
        board.Columns = 4;
        board.Tiles = [board.Tiles[1], board.Tiles[0]];

        // Act
        var isRefusedWriteWritten = await page.WriteConfigurationAsync(board, CancellationToken.None);
        var columnsAfterRefusal = board.Columns;
        board.Columns = 3;
        var isLaterWriteWritten = await page.WriteConfigurationAsync(board, CancellationToken.None);

        // Assert
        Assert.False(isRefusedWriteWritten);
        Assert.Equal(2, columnsAfterRefusal);
        Assert.Equal([1, 2], board.Tiles.Select(tile => tile.Position));
        Assert.Same(leaf, page.Children["leaf"]);
        Assert.Equal(5, leaf.Count);
        Assert.True(isLaterWriteWritten);
        Assert.Equal(
            $":: {LeafType}#leaf Count=1\n::\n\n" +
            $":: {BoardType}#board Columns=3\n::: Tile Position=1\n:::\n::: Tile Position=2\n:::\n::\n",
            await fixture.ReadAsync("page.md"));
    }

    [Fact]
    public async Task WhenAnotherBlockOfThePageChanges_ThenTheConfigurationOfAnUnchangedBlockAndOfTheBlocksInsideItIsNotAppliedAgain()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var content =
            $":: {CallbackType}#callback Label=a\n::\n\n" +
            $":: {BoardType}#board Columns=2\n::: Tile Position=1\n:::: {CallbackType}#inner Label=b\n::::\n:::\n::\n\n" +
            $":: {LeafType}#leaf Count={{0}}\n::\n";
        var page = await fixture.AddPageAsync("page.md", string.Format(content, 1));
        var callback = Assert.IsType<TestCallback>(((IPathScope)page).TryGetNamedSubject("callback"));
        var inner = Assert.IsType<TestCallback>(((IPathScope)page).TryGetNamedSubject("inner"));
        var applyCount = 0;
        callback.OnApply = inner.OnApply = () =>
        {
            Interlocked.Increment(ref applyCount);
            return Task.CompletedTask;
        };

        // Act
        await fixture.UpdatePageAsync(page, string.Format(content, 2));

        // Assert
        Assert.Equal(2, Assert.IsType<TestLeaf>(page.Children["leaf"]).Count);
        Assert.Same(callback, ((IPathScope)page).TryGetNamedSubject("callback"));
        Assert.Same(inner, ((IPathScope)page).TryGetNamedSubject("inner"));
        Assert.Equal(0, applyCount);
    }

    public static TheoryData<string, string> OutsideChanges => new()
    {
        // A definition of a link that the block uses, added and changed.
        { "{0}", "{0}\n[n]: https://example.com\n" },
        { "{0}\n[n]: https://example.com\n", "{0}\n[n]: https://example.org\n" },

        // A footnote that the block uses, and one above that takes its number.
        { "{0}", "{0}\n[^1]: The note.\n" },
        { "{0}\n[^1]: The note.\n", "Above[^2].\n\n{0}\n[^1]: The note.\n[^2]: Another.\n" },

        // A heading above with the text of the heading in the block, which takes its id.
        { "{0}", "# Head\n\n{0}" },

        // Lines above, which move the line that the error of the invalid block names.
        { "{0}", "Above.\n\n{0}" }
    };

    [Theory]
    [MemberData(nameof(OutsideChanges))]
    public async Task WhenSomethingOutsideAnUnchangedBlockChangesItsText_ThenItShowsTheSameAsAfterTheFirstLoad(string before, string after)
    {
        // Arrange: the text stands in the default slot, in the slots that take content, in a value of a slot, and in a widget.
        const string text = "# Head\n\nSee [note][n] and this[^1] {{ inner/Count }}.\n\n";
        var block =
            $":: {Namespace}.TestPanel#panel\n{text}" +
            $":::: {LeafType}#inner Count=1\n::::\n\n" +
            $"::: Footer\n{text}:::\n" +
            $"::: Row\n{text}:::: {Namespace}.TestPanel#nested\n{text}::::\n:::\n" +
            $"::: Item\n{text}:::: Invalid=1\n::::\n:::\n::\n";
        var fixture = await MarkdownPageFixture.CreateAsync();
        var page = await fixture.AddPageAsync("page.md", before.Replace("{0}", block));
        var panel = Assert.IsType<TestPanel>(page.Children["panel"]);
        var row = Assert.Single(panel.Rows);
        var nested = ((IPathScope)page).TryGetNamedSubject("nested");
        Assert.NotNull(nested);

        // Act
        await fixture.UpdatePageAsync(page, after.Replace("{0}", block));

        // Assert
        var loadedPage = await fixture.AddPageAsync("loaded.md", after.Replace("{0}", block));
        Assert.Equal(GetText(loadedPage), GetText(page).Replace("page.md", "loaded.md"));
        Assert.Same(panel, page.Children["panel"]);
        Assert.Same(row, Assert.Single(panel.Rows));
        Assert.Same(nested, ((IPathScope)page).TryGetNamedSubject("nested"));
    }

    [Fact]
    public async Task WhenSomethingOutsideAnUnchangedBlockChangesItsText_ThenItsUnsavedValuesAreKept()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var board =
            $":: {BoardType}#board Columns=2\n::: Tile Position=1\nSee [note][n].\n:::\n" +
            $"::: Tile Position=2\nSee [note][n].\n:::: {LeafType}#replaced Count=1\n::::\n:::\n" +
            "::: Tile Position=3\nSee [note][n].\n:::\n::\n";
        var page = await fixture.AddPageAsync("page.md", board);
        var testBoard = Assert.IsType<TestBoard>(page.Children["board"]);
        var (first, second, removed) = (testBoard.Tiles[0], testBoard.Tiles[1], testBoard.Tiles[2]);
        var replaced = ((IPathScope)page).TryGetNamedSubject("replaced");
        var (added, child) = (new TestTile { Position = 9 }, new TestLeaf());
        testBoard.Columns = 5;
        testBoard.Tiles = [first, second, added];
        first.Position = 7;
        second.Child = child;

        // Act
        await fixture.UpdatePageAsync(page, board + "\n[n]: https://example.com\n");

        // Assert
        Assert.Contains("https://example.com", GetText(first.Child));
        Assert.Equal((5, 7), (testBoard.Columns, first.Position));
        Assert.Equal([first, second, added], testBoard.Tiles);
        Assert.Same(child, second.Child);

        // The blocks still have their subjects, which the save of the board needs to find the blocks that it changes.
        Assert.Equal([testBoard, first, second, replaced, removed], Enumerable.Range(0, 5).Select(page.GetBlockSubject));

        // Act
        second.Child = null;
        var isWritten = await page.WriteConfigurationAsync(testBoard, CancellationToken.None);

        // Assert
        Assert.True(isWritten);
        Assert.Equal([7, 2, 9], Assert.IsType<TestBoard>(page.Children["board"]).Tiles.Select(tile => tile.Position));
    }

    [Fact]
    public async Task WhenContentOfAnUnchangedBlockWasMovedInMemory_ThenItsTextIsUpdatedWhereItIsNow()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var block =
            $":: {Namespace}.TestPanel#panel\n" +
            $"::: Item\nA [n]\n:::: {LeafType} Count=1\n::::\n:::\n" +
            $"::: Item\nB [n]\n:::: {LeafType} Count=2\n::::\n:::\n::\n";
        var page = await fixture.AddPageAsync("page.md", block);
        var panel = Assert.IsType<TestPanel>(page.Children["panel"]);
        var first = Assert.IsType<TestLeaf>(page.GetBlockSubject(2));
        var second = Assert.IsType<TestLeaf>(page.GetBlockSubject(4));
        second.Count = 5;
        panel.Items = [panel.Items[1]];

        // Act
        await fixture.UpdatePageAsync(page, block + "\n[n]: https://example.com\n");

        // Assert
        var text = GetText(Assert.Single(panel.Items));
        Assert.Contains("B <a href=\"https://example.com\"", text);
        Assert.DoesNotContain("A ", text);
        Assert.Equal(5, second.Count);
        Assert.Same(first, page.GetBlockSubject(2));
        Assert.Same(second, page.GetBlockSubject(4));
    }

    [Fact]
    public async Task WhenContentThatWasReplacedInMemoryIsPutBack_ThenItShowsTheTextOfTheReloadBetween()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var block = $":: {Namespace}.TestPanel#panel\nA [n]\n::\n";
        var page = await fixture.AddPageAsync("page.md", block);
        var panel = Assert.IsType<TestPanel>(page.Children["panel"]);
        var content = Assert.IsType<MarkdownFragment>(panel.Content);
        panel.Content = new TestLeaf();

        // Act
        await fixture.UpdatePageAsync(page, block + "\n[n]: https://example.com\n");
        panel.Content = content;
        await fixture.UpdatePageAsync(page, block + "\n[n]: https://example.com\n\nBelow.\n");

        // Assert
        Assert.Contains("(2, 2)<p>A <a href=\"https://example.com\"", GetText(content, page));
    }

    [Fact]
    public async Task WhenTheExpressionInTheTitleOfALinkDefinitionChanges_ThenAnUnchangedBlockShowsTheNewExpression()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var block = $":: {Namespace}.TestPanel#panel\nSee [n].\n::\n\n";
        var page = await fixture.AddPageAsync("page.md", block + "[n]: https://example.com \"{{ x/Count }}\"\n");
        Assert.Contains("{x/Count}", GetText(page));

        // Act
        await fixture.UpdatePageAsync(page, block + "[n]: https://example.com \"{{ y/Count }}\"\n");

        // Assert
        Assert.Contains("{y/Count}", GetText(page));
    }

    [Theory]
    [InlineData("Row")]
    [InlineData("Footer")]
    public async Task WhenAReloadIsCanceledAfterItUpdatedTheTextOfABlock_ThenTheNextReloadShowsTheTextOfThePage(string slot)
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var content =
            $":: {Namespace}.TestPanel#panel\n::: {slot}\nA [n]\n:::\n" +
            $"::: Item\n:::: {CallbackType}#callback Label={{0}}\n::::\n:::\n::\n\n[n]: https://example.{{1}}\n";
        var page = await fixture.AddPageAsync("page.md", string.Format(content, 1, "com"));
        var callback = Assert.IsType<TestCallback>(((IPathScope)page).TryGetNamedSubject("callback"));

        // Act
        await CancelReloadAsync(fixture, page, string.Format(content, 2, "org"), callback);
        await fixture.UpdatePageAsync(page, string.Format(content, 1, "com"));

        // Assert
        var text = GetText(page);
        Assert.Contains("https://example.com", text);
        Assert.DoesNotContain("https://example.org", text);
    }

    [Theory]
    [InlineData("::", "{0}")]
    [InlineData("::::", $":: {BoardType}#board\n::: Tile\n{{0}}:::\n::\n")]
    public async Task WhenAReloadIsCanceledWhileABlockAppliesItsConfiguration_ThenTheNextReloadAppliesTheEarlierTextAgain(string fence, string around)
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var content = string.Format(around, $"{fence} {CallbackType}#callback Label={{0}}\n{fence}\n");
        var page = await fixture.AddPageAsync("page.md", string.Format(content, 1));
        var callback = Assert.IsType<TestCallback>(((IPathScope)page).TryGetNamedSubject("callback"));

        // Act
        await CancelReloadAsync(fixture, page, string.Format(content, 2), callback);
        await fixture.UpdatePageAsync(page, string.Format(content, 1));

        // Assert
        Assert.Equal("1", Assert.IsType<TestCallback>(((IPathScope)page).TryGetNamedSubject("callback")).Label);
    }

    [Fact]
    public async Task WhenARecreateOnChangeValueChangesAfterACanceledReload_ThenANewInstanceIsCreated()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var content = $":: {typeof(RecreatingTestLeaf).FullName}#leaf Name={{0}} Shape={{1}}\n::\n\n:: {CallbackType}#after Label={{0}}\n::\n";
        var page = await fixture.AddPageAsync("page.md", string.Format(content, 1, "round"));
        var leaf = page.Children["leaf"];
        await CancelReloadAsync(fixture, page, string.Format(content, 2, "round"), Assert.IsType<TestCallback>(page.Children["after"]));

        // Act
        await fixture.UpdatePageAsync(page, string.Format(content, 2, "square"));

        // Assert
        var reloaded = Assert.IsType<RecreatingTestLeaf>(page.Children["leaf"]);
        Assert.NotSame(leaf, reloaded);
        Assert.Equal("square", reloaded.Shape);
    }

    [Fact]
    public async Task WhenAReloadWasCanceledAfterItAppliedABlock_ThenALaterChangeOutsideKeepsTheUnsavedValuesInIt()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        const string content =
            $":: {BoardType}#board\n::: Tile\nA [n]\n:::: {LeafType}#leaf Count={{0}}\n::::\n:::\n::\n\n" +
            $":: {CallbackType}#after Label={{0}}\n::\n";
        var page = await fixture.AddPageAsync("page.md", string.Format(content, 1));
        var leaf = Assert.IsType<TestLeaf>(((IPathScope)page).TryGetNamedSubject("leaf"));
        await CancelReloadAsync(fixture, page, string.Format(content, 2), Assert.IsType<TestCallback>(page.Children["after"]));

        // Act
        await fixture.UpdatePageAsync(page, string.Format(content, 2));
        var countAfterReload = leaf.Count;
        leaf.Count = 50;
        await fixture.UpdatePageAsync(page, string.Format(content, 2) + "\n[n]: https://example.com\n");

        // Assert
        Assert.Equal(2, countAfterReload);
        Assert.Equal(50, leaf.Count);
        Assert.Contains("https://example.com", GetText(Assert.IsType<TestBoard>(page.Children["board"]).Tiles[0].Child));
    }

    [Fact]
    public async Task WhenTheUpdateOfABlockInsideAnUnchangedBlockFails_ThenALaterReloadRemovesItsErrorBox()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var block = $":: {BoardType}#board\n::: Tile\n:::: {Namespace}.TestRow#inner\nB [n]\n::::\n:::\n::\n";
        var page = await fixture.AddPageAsync("page.md", block);
        var handler = new FailingHandler();
        fixture.Services.GetRequiredService<IInterceptorSubjectContext>().AddService<ILifecycleHandler>(handler);
        handler.FailsFor = "https://example.com";
        await fixture.UpdatePageAsync(page, block + "\n[n]: https://example.com\n");
        Assert.Single(PageErrorBoxes.FindMessages(page));

        // Act
        handler.FailsFor = null;
        await fixture.UpdatePageAsync(page, block + "\n[n]: https://example.com\n\nBelow.\n");

        // Assert
        Assert.Empty(PageErrorBoxes.FindMessages(page));
        Assert.NotNull(page.GetBlockSubject(2));
        Assert.Contains("https://example.com", GetText(page.GetBlockSubject(2)));
    }

    [Fact]
    public async Task WhenAChangeIsMadeAfterACanceledReload_ThenTheNextReloadOfTheSameTextKeepsIt()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        const string content =
            $":: {BoardType}#board\n::: Tile\n:::: {LeafType}#leaf Count={{0}}\n::::\n:::\n::\n\n" +
            $":: {CallbackType}#after Label={{0}}\n::\n";
        var page = await fixture.AddPageAsync("page.md", string.Format(content, 1));
        var board = Assert.IsType<TestBoard>(page.Children["board"]);
        var leaf = Assert.IsType<TestLeaf>(((IPathScope)page).TryGetNamedSubject("leaf"));
        await CancelReloadAsync(fixture, page, string.Format(content, 2), Assert.IsType<TestCallback>(page.Children["after"]));
        var added = new TestTile { Position = 9 };
        board.Tiles = [.. board.Tiles, added];
        leaf.Count = 50;

        // Act
        await fixture.UpdatePageAsync(page, string.Format(content, 2));

        // Assert
        Assert.Equal(50, leaf.Count);
        Assert.Same(added, board.Tiles[^1]);
        Assert.Equal(2, board.Tiles.Length);
        Assert.True(await page.WriteConfigurationAsync(board, CancellationToken.None));
        Assert.Contains("Position=9", await fixture.ReadAsync("page.md"));
    }

    // Reads the text into the page until the callback applies its configuration.
    private static async Task CancelReloadAsync(MarkdownPageFixture fixture, MarkdownFile page, string content, TestCallback callback)
    {
        using var cancellation = new CancellationTokenSource();
        callback.OnApply = () =>
        {
            cancellation.Cancel();
            return Task.FromCanceled(cancellation.Token);
        };

        var parser = fixture.Services.GetRequiredService<MarkdownContentParser>();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => parser.ParseAsync(content, page, page.Children, cancellation.Token));
        callback.OnApply = null;
    }

    // What the subject shows, in the order of the page, with the lines of each text that can be edited or shown in the source.
    private static string GetText(IInterceptorSubject? subject, MarkdownFile? page = null)
    {
        page ??= subject as MarkdownFile;
        return subject switch
        {
            null => string.Empty,
            HtmlSegment html => $"{(page is null ? null : page.GetTextBlockLines(html))}{html.Html}",
            RenderExpression expression => $"{{{expression.Text}}}",
            MarkdownFile file => string.Concat(file.Children.Values.Select(child => GetText(child, page))),
            MarkdownFragment fragment => string.Concat(fragment.Children.Values.Select(child => GetText(child, page))),
            TestPanel panel => string.Concat(
                new[] { panel.Content, panel.Footer }.Concat(panel.Rows).Concat(panel.Items).Select(child => $"[{GetText(child, page)}]")),
            TestRow row => GetText(row.Content, page),
            _ => subject.GetType().Name
        };
    }

    private sealed class FailingHandler : ILifecycleHandler
    {
        public string? FailsFor { get; set; }

        public void HandleLifecycleChange(SubjectLifecycleChange change)
        {
            if (change.IsContextAttach && FailsFor is { } text && change.Subject is HtmlSegment html && html.Html.Contains(text))
            {
                throw new InvalidOperationException("Fails.");
            }
        }
    }
}
