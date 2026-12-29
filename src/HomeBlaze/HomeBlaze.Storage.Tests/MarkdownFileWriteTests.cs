using FluentStorage.Storage;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Services;
using HomeBlaze.Services.Messaging;
using HomeBlaze.Storage.Abstractions;
using HomeBlaze.Storage.Abstractions.Attributes;
using HomeBlaze.Storage.Files;
using HomeBlaze.Storage.Internal;
using HomeBlaze.Storage.Pages;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;

namespace HomeBlaze.Storage.Tests;

public class MarkdownFileWriteTests : IAsyncLifetime
{
    private const string NotEditableMessage = "This page is not editable. The access policy does not allow it.";

    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("homeblaze-markdown-");
    private readonly List<FluentStorageContainer> _storages = [];

    [Fact]
    public async Task WhenAWidgetIsInsertedIntoAPageOfTheStorage_ThenTheResultNamesTheSubjectOfItsBlock()
    {
        // Arrange
        WriteFile("Cards.md", "# Cards\n");
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Cards.md"]);

        // Act
        var result = await markdown.InsertWidgetAsync(
            markdown, null, new HomeBlaze.Components.Card { Title = "Added" }, "added", CancellationToken.None);

        // Assert
        Assert.True(result.IsWritten);
        Assert.Same(markdown.Children["added"], result.Subject);
    }

    [Fact]
    public async Task WhenReplacingTheContent_ThenTheFileTheContentAndTheParsedChildrenAreUpdated()
    {
        // Arrange
        WriteFile("Notes.md", "# Old heading");
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);

        // Act
        await markdown.ReplaceContentAsync("# New heading\n\nBody", FixedPermissions.Unrestricted, CancellationToken.None);

        // Assert
        Assert.Equal("# New heading\n\nBody", ReadFile("Notes.md"));
        Assert.Equal("# New heading\n\nBody", markdown.Content);
        Assert.Contains(markdown.Children.Values.OfType<HtmlSegment>(), segment => segment.Html.Contains("New heading"));
        Assert.DoesNotContain(markdown.Children.Values.OfType<HtmlSegment>(), segment => segment.Html.Contains("Old heading"));
    }

    [Fact]
    public async Task WhenAParagraphOfAPageOfTheStorageIsReplaced_ThenTheResultNamesTheSegmentOfTheNewText()
    {
        // Arrange
        WriteFile("Notes.md", "# Notes\n\nOld text.\n");
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);
        var segment = markdown.Children.Values.OfType<HtmlSegment>().Single(candidate => candidate.Html.Contains("Old text."));

        // Act
        var result = await markdown.ReplaceTextBlockAsync(segment, "Old text.", "New text.", CancellationToken.None);

        // Assert
        Assert.Equal("# Notes\n\nNew text.\n", ReadFile("Notes.md"));
        var written = Assert.IsType<HtmlSegment>(result.Subject);
        Assert.Contains("New text.", written.Html);
        Assert.Contains(written, markdown.Children.Values);
    }

    [Fact]
    public async Task WhenTextIsInsertedIntoAPageOfTheStorage_ThenTheResultNamesTheSegmentOfTheText()
    {
        // Arrange
        WriteFile("Notes.md", "# Notes\n\nOld text.\n");
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);

        // Act
        var result = await markdown.InsertTextAsync(markdown, null, "Added text.", CancellationToken.None);

        // Assert
        Assert.Equal("# Notes\n\nOld text.\n\nAdded text.\n", ReadFile("Notes.md"));
        var written = Assert.IsType<HtmlSegment>(result.Subject);
        Assert.Contains("Added text.", written.Html);
        Assert.Contains(written, markdown.Children.Values);
    }

    [Fact]
    public async Task WhenTextWithACardReplacesAParagraph_ThenTheResultNamesTheNewCardAndTheOtherCardKeepsItsSubject()
    {
        // Arrange
        WriteFile("Cards.md", "# Cards\n\nOld text.\n\n:: HomeBlaze.Components.Card#first Title=First\n::\n");
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Cards.md"]);
        var first = markdown.Children["first"];
        var segment = markdown.Children.Values.OfType<HtmlSegment>().Single(candidate => candidate.Html.Contains("Old text."));

        // Act
        var result = await markdown.ReplaceTextBlockAsync(
            segment, "Old text.", "New text.\n\n:: HomeBlaze.Components.Card#added Title=Added\n::", CancellationToken.None);

        // Assert
        Assert.Equal(
            "# Cards\n\nNew text.\n\n:: HomeBlaze.Components.Card#added Title=Added\n::\n\n:: HomeBlaze.Components.Card#first Title=First\n::\n",
            ReadFile("Cards.md"));
        Assert.Same(markdown.Children["added"], result.Subject);
        Assert.Equal("Added", Assert.IsType<HomeBlaze.Components.Card>(result.Subject).Title);
        Assert.Same(first, markdown.Children["first"]);
    }

    [Theory]
    [InlineData("# Cards\n\nOld text.\n\n:: HomeBlaze.Components.Card#first Title=First\n::\n")]
    [InlineData("# Cards\n\n:: HomeBlaze.Components.Card#first Title=First\n::\n\nOld text.\n")]
    public async Task WhenTextWithACardReusesTheNameOfAnotherCard_ThenTheChangeIsRefusedAndTheCardKeepsItsSubject(string source)
    {
        // Arrange
        WriteFile("Cards.md", source);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Cards.md"]);
        var first = markdown.Children["first"];
        var segment = markdown.Children.Values.OfType<HtmlSegment>().Single(candidate => candidate.Html.Contains("Old text."));

        // Act
        var result = await markdown.ReplaceTextBlockAsync(
            segment, "Old text.", ":: HomeBlaze.Components.Card#first Title=Copy\n::", CancellationToken.None);

        // Assert
        Assert.Equal("The name 'first' is already used on this page.", result.Refusal);
        Assert.Equal(source, ReadFile("Cards.md"));
        Assert.Same(first, markdown.Children["first"]);
        Assert.Equal("First", Assert.IsType<HomeBlaze.Components.Card>(first).Title);
    }

    [Fact]
    public async Task WhenTextWithAWidgetOfAnUnknownTypeIsWritten_ThenTheResultNamesTheTextAfterIt()
    {
        // Arrange
        WriteFile("Notes.md", "# Notes\n\nOld text.\n");
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);
        var segment = markdown.Children.Values.OfType<HtmlSegment>().Single(candidate => candidate.Html.Contains("Old text."));

        // Act
        var result = await markdown.ReplaceTextBlockAsync(
            segment, "Old text.", ":: Demo.Unknown\n::\n\nAfter the widget.", CancellationToken.None);

        // Assert
        Assert.True(result.IsWritten);
        Assert.Equal("# Notes\n\n:: Demo.Unknown\n::\n\nAfter the widget.\n", ReadFile("Notes.md"));
        var written = Assert.IsType<HtmlSegment>(result.Subject);
        Assert.Contains("After the widget.", written.Html);
    }

    [Fact]
    public async Task WhenATextBlockOfAPageOfTheStorageIsMoved_ThenTheResultNamesTheSegmentOfTheMovedText()
    {
        // Arrange
        WriteFile("Notes.md", "# Notes\n\nFirst.\n\nSecond.\n");
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);
        var segment = markdown.Children.Values.OfType<HtmlSegment>().Single(candidate => candidate.Html.Contains("Second."));

        // Act
        var result = await markdown.MoveBlockAsync(segment, -1, CancellationToken.None);

        // Assert
        Assert.Equal("# Notes\n\nSecond.\n\nFirst.\n", ReadFile("Notes.md"));
        var moved = Assert.IsType<HtmlSegment>(result.Subject);
        Assert.Contains("Second.", moved.Html);
        Assert.Contains(moved, markdown.Children.Values);
    }

    [Fact]
    public async Task WhenTextInsideACardIsReplaced_ThenTheContentOfTheCardShowsTheNewText()
    {
        // Arrange
        WriteFile("Cards.md", "# Cards\n\n:: HomeBlaze.Components.Card#card Title=A\nCard body.\n::\n");
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Cards.md"]);
        var card = Assert.IsType<HomeBlaze.Components.Card>(markdown.Children["card"]);
        var segment = Assert.IsType<MarkdownFragment>(card.Content).Children.Values.OfType<HtmlSegment>()
            .Single(candidate => candidate.Html.Contains("Card body."));

        // Act
        var result = await markdown.ReplaceTextBlockAsync(segment, "Card body.", "Changed body.", CancellationToken.None);

        // Assert
        Assert.Equal("# Cards\n\n:: HomeBlaze.Components.Card#card Title=A\nChanged body.\n::\n", ReadFile("Cards.md"));
        var content = Assert.IsType<MarkdownFragment>(card.Content);
        Assert.Contains("Changed body.", Pages.MarkdownPageFixture.Html(content.Children));
        Assert.DoesNotContain("Card body.", Pages.MarkdownPageFixture.Html(content.Children));
        Assert.Contains(Assert.IsType<HtmlSegment>(result.Subject), content.Children.Values);
    }

    [Fact]
    public async Task WhenTheTextOfAPageWithCarriageReturnsIsReplaced_ThenTheTextFromTheFileMatchesAndTheLineEndingsStay()
    {
        // Arrange
        WriteFile("Notes.md", "# Notes\r\n\r\nFirst line\r\nsecond line.\r\n");
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);
        var segment = markdown.Children.Values.OfType<HtmlSegment>().Single(candidate => candidate.Html.Contains("First line"));
        var expectedText = markdown.GetTextBlockText(segment);

        // Act
        var result = await markdown.ReplaceTextBlockAsync(segment, expectedText!, "New line\nnext line.", CancellationToken.None);

        // Assert
        Assert.Equal("First line\nsecond line.", expectedText);
        Assert.True(result.IsWritten);
        Assert.Equal("# Notes\r\n\r\nNew line\r\nnext line.\r\n", ReadFile("Notes.md"));
    }

    [Fact]
    public async Task WhenTheNewContentExceedsTheSizeLimit_ThenItIsRejectedAndTheFileIsUnchanged()
    {
        // Arrange
        WriteFile("Notes.md", "# Heading");
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => markdown.ReplaceContentAsync(new string('a', MarkdownFile.MaxContentSize + 1), FixedPermissions.Unrestricted, CancellationToken.None));
        Assert.Contains("65536", exception.Message);
        Assert.Equal("# Heading", ReadFile("Notes.md"));
    }

    [Fact]
    public async Task WhenTheNewContentIsExactlyAtTheSizeLimit_ThenItIsWritten()
    {
        // Arrange
        WriteFile("Notes.md", "# Heading");
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);
        var content = new string('a', MarkdownFile.MaxContentSize);

        // Act
        await markdown.ReplaceContentAsync(content, FixedPermissions.Unrestricted, CancellationToken.None);

        // Assert
        Assert.Equal(content, ReadFile("Notes.md"));
    }

    [Fact]
    public async Task WhenReplacingAUniquePassage_ThenOnlyThatPassageChanges()
    {
        // Arrange
        WriteFile("Notes.md", "# Heading\n\nThe freezer is at {{ /Kitchen/Freezer/Temperature }}.\n\nEnd");
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);

        // Act
        await markdown.ReplaceTextAsync("The freezer is at", "The kitchen freezer is at", FixedPermissions.Unrestricted, CancellationToken.None);

        // Assert
        var expected = "# Heading\n\nThe kitchen freezer is at {{ /Kitchen/Freezer/Temperature }}.\n\nEnd";
        Assert.Equal(expected, ReadFile("Notes.md"));
        Assert.Equal(expected, markdown.Content);
    }

    [Fact]
    public async Task WhenThePassageIsNotFound_ThenItIsRejectedAndTheFileIsUnchanged()
    {
        // Arrange
        WriteFile("Notes.md", "# Heading");
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => markdown.ReplaceTextAsync("# Other", "# New", FixedPermissions.Unrestricted, CancellationToken.None));
        Assert.Contains("was not found", exception.Message);
        Assert.Equal("# Heading", ReadFile("Notes.md"));
    }

    [Theory]
    [InlineData("one two one", "one")]
    [InlineData("aaa", "aa")]
    public async Task WhenThePassageOccursMoreThanOnce_ThenItIsRejectedAndTheFileIsUnchanged(string content, string oldText)
    {
        // Arrange
        WriteFile("Notes.md", content);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => markdown.ReplaceTextAsync(oldText, "x", FixedPermissions.Unrestricted, CancellationToken.None));
        Assert.Contains("more than once", exception.Message);
        Assert.Equal(content, ReadFile("Notes.md"));
    }

    [Fact]
    public async Task WhenThePassageIsEmpty_ThenItIsRejected()
    {
        // Arrange
        WriteFile("Notes.md", "# Heading");
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(() => markdown.ReplaceTextAsync("", "x", FixedPermissions.Unrestricted, CancellationToken.None));
        Assert.Equal("# Heading", ReadFile("Notes.md"));
    }

    [Theory]
    [InlineData("\n", "\n", true)]
    [InlineData("\r\n", "\r\n", true)]
    [InlineData("\n", "\r\n", false)]
    [InlineData("\r\n", "\n", false)]
    public async Task WhenReplacingMultilineText_ThenOnlyExactLineEndingsMatch(
        string lineEnding, string passageLineEnding, bool matches)
    {
        // Arrange
        var content = $"# Notes{lineEnding}{lineEnding}First line{lineEnding}second line.{lineEnding}";
        WriteFile("Notes.md", content);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);
        var passage = $"First line{passageLineEnding}second line.";

        // Act & Assert
        if (matches)
        {
            await markdown.ReplaceTextAsync(passage, "Changed.", FixedPermissions.Unrestricted, CancellationToken.None);
            Assert.Equal($"# Notes{lineEnding}{lineEnding}Changed.{lineEnding}", ReadFile("Notes.md"));
        }
        else
        {
            await Assert.ThrowsAsync<ArgumentException>(
                () => markdown.ReplaceTextAsync(passage, "Changed.", FixedPermissions.Unrestricted, CancellationToken.None));
            Assert.Equal(content, ReadFile("Notes.md"));
        }
    }

    [Fact]
    public async Task WhenTheReplacementMakesTheFileExceedTheSizeLimit_ThenItIsRejectedAndTheFileIsUnchanged()
    {
        // Arrange
        WriteFile("Notes.md", "# Heading");
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(
            () => markdown.ReplaceTextAsync("Heading", new string('a', MarkdownFile.MaxContentSize), FixedPermissions.Unrestricted, CancellationToken.None));
        Assert.Equal("# Heading", ReadFile("Notes.md"));
    }

    [Fact]
    public async Task WhenTheFileChangedOnDiskSinceItWasLoaded_ThenThePassageIsReplacedInTheCurrentSource()
    {
        // Arrange
        WriteFile("Notes.md", "# Heading\n\nfirst");
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);
        WriteFile("Notes.md", "# Heading\n\nfirst\n\nadded by an editor");

        // Act
        await markdown.ReplaceTextAsync("first", "changed", FixedPermissions.Unrestricted, CancellationToken.None);

        // Assert
        Assert.Equal("# Heading\n\nchanged\n\nadded by an editor", ReadFile("Notes.md"));
    }

    [Fact]
    public async Task WhenReplaceTextRunsDuringAnotherWrite_ThenItWaitsAndReplacesInTheWrittenSource()
    {
        // Arrange - an editor save whose content is still being written.
        WriteFile("Notes.md", "# Heading\n\nold");
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);
        using var savedContent = new GatedStream("# Heading\n\nsaved by the editor"u8.ToArray());
        var save = markdown.WriteAsync(savedContent, CancellationToken.None);
        await savedContent.Started;

        // Act
        var replace = markdown.ReplaceTextAsync("saved by the editor", "changed by an agent", FixedPermissions.Unrestricted, CancellationToken.None);
        savedContent.Open();
        await Task.WhenAll(save, replace);

        // Assert
        Assert.Equal("# Heading\n\nchanged by an agent", ReadFile("Notes.md"));
        Assert.Equal("# Heading\n\nchanged by an agent", markdown.Content);
    }

    [Fact]
    public async Task WhenReplaceTextRunsDuringASaveOfTheEditor_ThenItWaitsAndReplacesInTheSavedSource()
    {
        // Arrange - the page editor saves its text through WriteAsync, and the storage is still writing it.
        WriteFile("Notes.md", "# Heading\n\nold");
        PausableStore? client = null;
        var storage = CreateStorage();
        storage.ClientDecorator = inner => client = new PausableStore(inner);
        await storage.ConnectAsync(CancellationToken.None);
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);
        var writeReached = client!.PauseNext(nameof(IStore.SetObject));
        var save = markdown.WriteAsync("# Heading\n\nsaved by the editor", CancellationToken.None);
        await writeReached;

        // Act
        var replace = markdown.ReplaceTextAsync("saved by the editor", "changed by an agent", FixedPermissions.Unrestricted, CancellationToken.None);
        client.Release();
        await Task.WhenAll(save, replace);

        // Assert
        Assert.Equal("# Heading\n\nchanged by an agent", ReadFile("Notes.md"));
        Assert.Equal("# Heading\n\nchanged by an agent", markdown.Content);
    }

    [Fact]
    public async Task WhenAConfigurationWriteBackRunsDuringAnotherWrite_ThenItWaitsAndWritesIntoTheWrittenSource()
    {
        // Arrange - an editor save whose content is still being written.
        WriteFile("Motors.md", "# Heading\n\n:: HomeBlaze.Samples.Motor#motor Name=Motor\n::\n");
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Motors.md"]);
        var motor = Assert.IsType<Samples.Motor>(markdown.Children["motor"]);
        using var savedContent = new GatedStream("# Saved by the editor\n\n:: HomeBlaze.Samples.Motor#motor Name=Motor\n::\n"u8.ToArray());
        var save = markdown.WriteAsync(savedContent, CancellationToken.None);
        await savedContent.Started;

        // Act
        motor.TargetSpeed = 1500;
        var writeBack = markdown.WriteConfigurationAsync(motor, CancellationToken.None);
        savedContent.Open();
        await Task.WhenAll(save, writeBack);

        // Assert
        var content = ReadFile("Motors.md");
        Assert.StartsWith("# Saved by the editor\n\n:: HomeBlaze.Samples.Motor#motor ", content);
        Assert.Contains("TargetSpeed=1500", content);
        Assert.Equal(content, markdown.Content);
    }

    [Fact]
    public async Task WhenTheWriteOfAStructureEditFails_ThenThePageStillDescribesTheFileAndTheNextEditLeavesTheFailedOneOut()
    {
        // Arrange
        const string content = "# Motors\n\n:: HomeBlaze.Samples.Motor#first Name=First\n::\n\n:: HomeBlaze.Samples.Motor#second Name=Second\n::\n";
        WriteFile("Motors.md", content);
        PausableStore? client = null;
        var storage = CreateStorage();
        storage.ClientDecorator = inner => client = new PausableStore(inner);
        await storage.ConnectAsync(CancellationToken.None);
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Motors.md"]);
        var first = markdown.Children["first"];
        var second = markdown.Children["second"];
        var writeReached = client!.PauseNext(nameof(IStore.SetObject));

        // Act
        var failedDelete = markdown.DeleteBlockAsync(first, CancellationToken.None);
        await writeReached;
        client.FailHangingCall(new IOException("The share is gone."));
        var failure = await Record.ExceptionAsync(() => failedDelete);
        var actionsAfterFailure = markdown.GetBlockActions(first);
        var contentAfterFailure = markdown.Content;
        var result = await markdown.DeleteBlockAsync(second, CancellationToken.None);

        // Assert
        Assert.IsType<IOException>(failure);
        Assert.True(actionsAfterFailure.CanDelete);
        Assert.Equal(content, contentAfterFailure);
        Assert.True(result.IsWritten);
        var written = ReadFile("Motors.md");
        Assert.Contains("HomeBlaze.Samples.Motor#first", written);
        Assert.DoesNotContain("HomeBlaze.Samples.Motor#second", written);
    }

    [Fact]
    public async Task WhenTheWriteOfAConfigurationFails_ThenTheExceptionPropagatesAndTheSubjectTakesTheFileAgain()
    {
        // Arrange
        const string content = "# Motors\n\n:: HomeBlaze.Samples.Motor#motor Name=Motor TargetSpeed=1000\n::\n";
        WriteFile("Motors.md", content);
        PausableStore? client = null;
        var storage = CreateStorage();
        storage.ClientDecorator = inner => client = new PausableStore(inner);
        await storage.ConnectAsync(CancellationToken.None);
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Motors.md"]);
        var motor = Assert.IsType<Samples.Motor>(markdown.Children["motor"]);
        var writeReached = client!.PauseNext(nameof(IStore.SetObject));

        // Act
        motor.TargetSpeed = 1500;
        var failedWrite = markdown.WriteConfigurationAsync(motor, CancellationToken.None);
        await writeReached;
        client.FailHangingCall(new IOException("The share is gone."));
        var failure = await Record.ExceptionAsync(() => failedWrite);

        // Assert
        Assert.IsType<IOException>(failure);
        Assert.Same(motor, markdown.Children["motor"]);
        Assert.Equal(1000, motor.TargetSpeed);
        Assert.Equal(content, markdown.Content);
        Assert.Equal(content, ReadFile("Motors.md"));
    }

    private static readonly string PageWithActiveContent = """
        # Motors

        <div class="note">Handle with care</div>

        ![Wiring](https://example.com/wiring.png)

        :: HomeBlaze.Samples.Motor#motor Name=Motor TargetSpeed=1000
        ::

        The motor runs at {{ motor/CurrentSpeed }} rpm.

        :: HomeBlaze.Components.Card#card Title="Motor Card"
        Card body.

        ::: Footer
        Card footer
        :::
        ::

        :: HomeBlaze.Components.TabLayout#tabs
        ::: Tab Title="First Tab"
        First tab text
        :::
        ::

        :: HomeBlaze.Components.FlowLayout#flow MinWidth=240
        ::: Item
        :::: HomeBlaze.Components.Widget Path=motor
        ::::
        :::
        ::

        :: HomeBlaze.Samples.Motor#jsonmotor Name=JsonMotor
        ```json
        { "TargetSpeed": 500 }
        ```
        ::

        :: {.highlight}
        Styled text
        ::

        End of the page.
        """.ReplaceLineEndings("\n");

    [Theory]
    // Widget blocks: added with or without a closing line, an argument, the name or the json block changed, removed.
    [InlineData("End of the page.", "End of the page.\n\n:: HomeBlaze.Samples.Motor#other\n::")]
    [InlineData("End of the page.", "End of the page.\n\n:: HomeBlaze.Samples.Motor")]
    [InlineData("TargetSpeed=1000", "TargetSpeed=2000")]
    [InlineData("Motor#motor", "Motor#othermotor")]
    [InlineData(":: HomeBlaze.Samples.Motor#motor Name=Motor TargetSpeed=1000\n::\n\n", "")]
    [InlineData("\"TargetSpeed\": 500", "\"TargetSpeed\": 900")]
    [InlineData("Name=Motor TargetSpeed=1000\n", "Name=Motor TargetSpeed=1000\n```json\n{ \"SimulationInterval\": \"00:00:01\" }\n```\n")]
    // A device added to a card.
    [InlineData("Card body.\n", "Card body.\n\n::: HomeBlaze.Samples.Motor#cardmotor\n:::\n")]
    // A closing line that closes nothing and a stray head line.
    [InlineData("End of the page.", "End of the page.\n\n::")]
    [InlineData("The motor runs at", ":: Note\nThe motor runs at")]
    // Active markup.
    [InlineData("rpm.", "rpm. <img src=x onerror=alert(1)>")]
    [InlineData("rpm.", "rpm.\n\n<script>alert(1)</script>")]
    [InlineData("Handle with care", "Handle <b onclick=\"alert(1)\">with</b> care")]
    [InlineData("# Motors", "# Motors {onclick=\"alert(1)\"}")]
    [InlineData("rpm.", "rpm. [Details](javascript:alert(1))")]
    [InlineData("rpm.", "rpm. [Details](jav&#x61;script:alert(1))")]
    [InlineData("rpm.", "rpm. [Details][manual]\n\n[manual]: JavaScript:alert(1)")]
    [InlineData("rpm.", "rpm. <javascript:alert(1)>")]
    [InlineData("rpm.", "rpm.\n\n![](https://www.youtube.com/watch?v=x)")]
    [InlineData("rpm.", "rpm.\n\n![](https://h/x.mp4)")]
    [InlineData("rpm.", "rpm. ![Pixel](https://tracker.example.com/pixel.png)")]
    [InlineData("rpm.", "rpm. ![Pixel][pixel]\n\n[pixel]: https://tracker.example.com/pixel.png")]
    [InlineData("rpm.", "rpm.\n\n:::warning\nCareful\n:::")]
    [InlineData("rpm.", "rpm.\n\n*[motor]: The motor of the page")]
    [InlineData("rpm.", "rpm.\n\n$$\nx^2\n$$")]
    [InlineData("rpm.", "rpm.\n\n```mermaid\ngraph TD; A-->B\n```")]
    [InlineData("(https://example.com/wiring.png)", "(https://example.com/other.png)")]
    public async Task WhenReplacingTextAddsChangesOrRemovesActiveContent_ThenItIsRejectedAndTheFileIsUnchanged(string oldText, string newText)
    {
        // Arrange
        WriteFile("Motors.md", PageWithActiveContent);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Motors.md"]);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => markdown.ReplaceTextAsync(oldText, newText, FixedPermissions.Unrestricted, CancellationToken.None));
        Assert.StartsWith("Only layout blocks can be added", exception.Message);
        Assert.Equal(PageWithActiveContent, ReadFile("Motors.md"));
    }

    [Theory]
    // A layout or card: its content, a slot block added, changed or removed, a typed slot such as a tab.
    [InlineData("Card body.", "Changed body.")]
    [InlineData("Card footer", "Changed footer")]
    [InlineData("::: Footer\nCard footer\n:::\n", "")]
    [InlineData("Title=\"First Tab\"", "Title=\"Renamed Tab\"")]
    [InlineData("First tab text\n:::\n", "First tab text\n:::\n::: Tab Title=\"Second Tab\"\nMore\n:::\n")]
    [InlineData("MinWidth=240", "MinWidth=480")]
    [InlineData("::::\n:::\n::\n", "::::\n:::\n::: Item\nAnother item\n:::\n::\n")]
    // Style blocks.
    [InlineData("Styled text", "Other styled text")]
    [InlineData("End of the page.", "End of the page.\n\n:: {.highlight}\nMore styled text\n::")]
    public async Task WhenReplacingTextChangesALayoutOrStyleBlock_ThenThePageIsWritten(string oldText, string newText)
    {
        // Arrange
        WriteFile("Motors.md", PageWithActiveContent);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Motors.md"]);

        // Act
        await markdown.ReplaceTextAsync(oldText, newText, FixedPermissions.Unrestricted, CancellationToken.None);

        // Assert
        Assert.Equal(PageWithActiveContent.Replace(oldText, newText), ReadFile("Motors.md"));
    }

    [Theory]
    [InlineData("The motor runs at", "The conveyor motor runs at")]
    [InlineData("End of the page.", "End of the page, with a note.\n\nAnother paragraph.")]
    [InlineData("# Motors", "# All motors")]
    [InlineData("rpm.", "rpm. See [the manual](https://example.com/manual) or [the notes](Notes.md).")]
    [InlineData("rpm.", "rpm.\n\n| Speed | State |\n|:-----:|------:|\n| 1000 | ok |\n\n- [x] checked[^1]\n\n[^1]: A footnote.")]
    [InlineData("<div class=\"note\">Handle with care</div>\n\n", "")]
    [InlineData("![Wiring](https://example.com/wiring.png)\n\n", "")]
    [InlineData("rpm.", "rpm.\n\n```csharp\nvar speed = 1000;\n```")]
    [InlineData("rpm.", "rpm.\n\n```text\n:: HomeBlaze.Samples.Motor\n::\n```")]
    [InlineData("# Motors", "# שלום עולם {dir=rtl}")]
    public async Task WhenReplacingTextKeepsTheBlocksAndTheActiveContent_ThenTheTextIsChanged(string oldText, string newText)
    {
        // Arrange
        WriteFile("Motors.md", PageWithActiveContent);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Motors.md"]);

        // Act
        await markdown.ReplaceTextAsync(oldText, newText, FixedPermissions.Unrestricted, CancellationToken.None);

        // Assert
        Assert.Equal(PageWithActiveContent.Replace(oldText, newText), ReadFile("Motors.md"));
    }

    [Fact]
    public async Task WhenTextIsAddedAfterABlockWithoutAClosingLine_ThenItIsRejectedBecauseItBelongsToTheBlock()
    {
        // Arrange
        const string content = "# Motors\n\n:: HomeBlaze.Samples.Motor#motor Name=Motor\nMotor text";
        WriteFile("Motors.md", content);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Motors.md"]);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(
            () => markdown.ReplaceTextAsync("Motor text", "Motor text\n\nAppended by an agent.", FixedPermissions.Unrestricted, CancellationToken.None));
        Assert.Equal(content, ReadFile("Motors.md"));
    }

    [Fact]
    public async Task WhenTheNewTextIsNestedBeyondTheDepthLimit_ThenItIsRejected()
    {
        // Arrange
        const string content = "# Motors\n\nText.";
        WriteFile("Motors.md", content);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Motors.md"]);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(
            () => markdown.ReplaceTextAsync("Text.", new string('[', 4096), FixedPermissions.Unrestricted, CancellationToken.None));
        Assert.Equal(content, ReadFile("Motors.md"));
    }

    private const string PageWithUnnamedBlock ="# Motors\n\n:: HomeBlaze.Samples.Motor Name=Unnamed\n::\n\nAfter the motor.";

    [Theory]
    [InlineData("# Motors", "# Motors at {{ /Devices/Speed }}")]
    [InlineData("# Motors\n\n", "# Motors\n\nThe speed is {{ /Devices/Speed }}.\n\n")]
    public async Task WhenAnExpressionIsAddedBeforeABlockWithoutAName_ThenTheTextIsChangedAndTheSubjectStays(string oldText, string newText)
    {
        // Arrange
        WriteFile("Motors.md", PageWithUnnamedBlock);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Motors.md"]);
        var motor = markdown.Children["Motor_0"];

        // Act
        await markdown.ReplaceTextAsync(oldText, newText, FixedPermissions.Unrestricted, CancellationToken.None);

        // Assert
        Assert.Equal(PageWithUnnamedBlock.Replace(oldText, newText), ReadFile("Motors.md"));
        Assert.Same(motor, markdown.Children["Motor_0"]);
    }

    [Fact]
    public async Task WhenAnExpressionIsAddedBeforeAnUnnamedCardWithAnUnnamedWidget_ThenBothKeepTheirSubjects()
    {
        // Arrange
        const string content = "# Cards\n\n:: HomeBlaze.Components.Card Title=Main\n::: HomeBlaze.Components.Widget Path=/Devices\n:::\n::\n";
        WriteFile("Cards.md", content);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Cards.md"]);
        var card = markdown.Children["Card_0"];

        // Act
        await markdown.ReplaceTextAsync("# Cards", "# Cards at {{ /Devices/Speed }}", FixedPermissions.Unrestricted, CancellationToken.None);

        // Assert
        Assert.Equal(content.Replace("# Cards", "# Cards at {{ /Devices/Speed }}"), ReadFile("Cards.md"));
        Assert.Same(card, markdown.Children["Card_0"]);
    }

    [Fact]
    public async Task WhenTheFirstTextIsAddedBeforeABlockWithoutAName_ThenTheTextIsChangedAndTheSubjectStays()
    {
        // Arrange
        const string content = ":: HomeBlaze.Samples.Motor Name=Unnamed\n::\n\nAfter the motor.";
        WriteFile("Motors.md", content);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Motors.md"]);
        var motor = markdown.Children["Motor_0"];

        // Act
        await markdown.ReplaceContentAsync("# Motors\n\n" + content, FixedPermissions.Unrestricted, CancellationToken.None);

        // Assert
        Assert.Equal("# Motors\n\n" + content, ReadFile("Motors.md"));
        Assert.Same(motor, markdown.Children["Motor_0"]);
    }

    [Theory]
    [InlineData("# Motors", "# All motors\n\nA paragraph added before the motor.")]
    [InlineData("After the motor.", "After the motor at {{ /Devices/Speed }}.\n\nAnd more.")]
    public async Task WhenTextChangesBeforeOrAfterABlockWithoutANameWithoutMovingIt_ThenTheTextIsChanged(string oldText, string newText)
    {
        // Arrange
        WriteFile("Motors.md", PageWithUnnamedBlock);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Motors.md"]);

        // Act
        await markdown.ReplaceTextAsync(oldText, newText, FixedPermissions.Unrestricted, CancellationToken.None);

        // Assert
        Assert.Equal(PageWithUnnamedBlock.Replace(oldText, newText), ReadFile("Motors.md"));
    }

    [Theory]
    [InlineData("- Item\n\n  :: HomeBlaze.Samples.Motor Password=s3cr3t\n  ```json\n  {\n    \"Password\": \"json-secret\"\n  }\n  ```\n  ::\n\nText at the end.")]
    [InlineData("> :: HomeBlaze.Samples.Motor Password=s3cr3t\n> ```json\n> {\n>   \"Password\": \"json-secret\"\n> }\n> ```\n> ::\n\nText at the end.")]
    [InlineData(":: Password=s3cr3t\n::\n\nText at the end.")]
    [InlineData("# Old\n\n```subject(gateway)\n{ \"password\": \"s3cr3t\" }\n```\n\nText at the end.")]
    public async Task WhenAPageHasHiddenValuesOutsideOfValidBlocks_ThenAnUnrelatedEditKeepsThemAndWritesNothingElse(string content)
    {
        // Arrange
        WriteFile("Motors.md", content);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Motors.md"]);

        // Act
        await markdown.ReplaceTextAsync("Text at the end.", "Changed text at the end.", FixedPermissions.Unrestricted, CancellationToken.None);

        // Assert
        Assert.Equal(content.Replace("Text at the end.", "Changed text at the end."), ReadFile("Motors.md"));
        Assert.DoesNotContain("s3cr3t", markdown.ReadRawContent());
    }

    [Theory]
    [InlineData("# Old\n\n```subject(gateway)\n{ \"password\": \"s3cr3t\" }\n```\n\nText.")]
    [InlineData("# Old\n\nText.\n\n```subject(gateway)\n{ \"password\": \"s3cr3t\" }\n")]
    public async Task WhenAnEditChangesAnOldSubjectFence_ThenItIsRejectedAndTheFileIsUnchanged(string content)
    {
        // Arrange
        WriteFile("Motors.md", content);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Motors.md"]);
        var view = markdown.ReadRawContent()!;

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => markdown.ReplaceContentAsync(view.Replace("***", "{ }"), FixedPermissions.Unrestricted, CancellationToken.None));
        Assert.StartsWith("Only layout blocks can be added", exception.Message);
        Assert.Equal(content, ReadFile("Motors.md"));
    }

    [Fact]
    public async Task WhenTextIsAddedAfterAnOldSubjectFenceWithoutAClosingFence_ThenItIsRejectedBecauseItBelongsToTheFence()
    {
        // Arrange
        const string content = "# Old\n\n```subject(gateway)\n{ \"password\": \"s3cr3t\" }\n";
        WriteFile("Motors.md", content);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Motors.md"]);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => markdown.ReplaceContentAsync(markdown.ReadRawContent() + "\nMore text.", FixedPermissions.Unrestricted, CancellationToken.None));
        Assert.StartsWith("Only layout blocks can be added", exception.Message);
        Assert.Equal(content, ReadFile("Motors.md"));
    }

    [Fact]
    public async Task WhenThePageHasWindowsLineEndingsAndTheNewContentHasLineFeeds_ThenTheBlocksKeepTheirText()
    {
        // Arrange
        const string content = "# Motors\r\n\r\n:: HomeBlaze.Samples.Motor#motor Name=Motor\r\n::\r\n\r\nText";
        WriteFile("Motors.md", content);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Motors.md"]);

        // Act
        await markdown.ReplaceContentAsync("# All motors\n\n:: HomeBlaze.Samples.Motor#motor Name=Motor\n::\n\nText", FixedPermissions.Unrestricted, CancellationToken.None);

        // Assert
        Assert.Equal("# All motors\n\n:: HomeBlaze.Samples.Motor#motor Name=Motor\r\n::\n\nText", ReadFile("Motors.md"));
    }

    [Fact]
    public async Task WhenReplacingTheContentRemovesABlock_ThenItIsRejected()
    {
        // Arrange
        WriteFile("Motors.md", PageWithActiveContent);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Motors.md"]);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(
            () => markdown.ReplaceContentAsync("# Motors\n\nNo motor any more.", FixedPermissions.Unrestricted, CancellationToken.None));
        Assert.Equal(PageWithActiveContent, ReadFile("Motors.md"));
    }

    [Theory]
    [InlineData(":: HomeBlaze.Samples.Motor Name=First\n::", ":: HomeBlaze.Samples.Motor Name=Second\n::")]
    [InlineData(":: HomeBlaze.Samples.Motor#first\n::", ":: HomeBlaze.Samples.Motor#second\n::")]
    public async Task WhenReplacingTheContentSwapsTwoUnnamedOrNamedDevices_ThenItIsRejected(string first, string second)
    {
        // Arrange
        var content = $"# Motors\n\n{first}\n\n{second}\n";
        WriteFile("Motors.md", content);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Motors.md"]);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(() => markdown.ReplaceContentAsync(
            $"# Motors\n\n{second}\n\n{first}\n", FixedPermissions.Unrestricted, CancellationToken.None));
        Assert.Equal(content, ReadFile("Motors.md"));
    }

    [Fact]
    public async Task WhenReplacingTheContentKeepsTheBlocksAndHtml_ThenItIsWritten()
    {
        // Arrange
        WriteFile("Motors.md", PageWithActiveContent);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Motors.md"]);
        var content = PageWithActiveContent.Replace("# Motors", "# All motors") + "\n\nUpdated by an agent.";

        // Act
        await markdown.ReplaceContentAsync(content, FixedPermissions.Unrestricted, CancellationToken.None);

        // Assert
        Assert.Equal(content, ReadFile("Motors.md"));
    }

    [Theory]
    [InlineData("# Notes\n\n:: HomeBlaze.Samples.Motor#motor Name=Motor\n::")]
    [InlineData("# Notes\n\n:: HomeBlaze.Samples.Motor")]
    [InlineData("# Notes\n\n:: HomeBlaze.Samples.Motor\n```json\n{ \"TargetSpeed\": 500 }\n```\n::")]
    [InlineData("# Notes\n\n:: HomeBlaze.Components.Card Title=Notes\nText.\n::")]
    [InlineData("# Notes\n\n:: HomeBlaze.Components.Card Title=Notes\nText\n\n::: Footer\nFooter\n:::\n::")]
    [InlineData("# Notes\n\n:: HomeBlaze.Components.TabLayout\n::: Tab Title=First\nText\n:::\n::")]
    [InlineData("# Notes\n\n:: HomeBlaze.Components.FlowLayout\n::: Item\nText\n:::\n::")]
    [InlineData("# Notes\n\n:: HomeBlaze.Components.Widget Path=/Devices/Motor\n::")]
    [InlineData("# Notes\n\n:: {.highlight}\nText\n::")]
    [InlineData("# Notes\n\n::")]
    [InlineData(":::note\nText\n:::")]
    [InlineData("# Notes\n\n<img src=x onerror=alert(1)>")]
    [InlineData("# Notes <span>inline</span>")]
    [InlineData("# Notes {style=\"color:red\"}")]
    [InlineData("[Run](javascript:alert(1))")]
    [InlineData("![](https://www.youtube.com/watch?v=x)")]
    public async Task WhenANewFileHasBlocksOrActiveContent_ThenCreatingItIsRejected(string content)
    {
        // Arrange
        var storage = await ConnectAsync();

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => storage.CreateMarkdownFileAsync("Notes.md", content, CancellationToken.None));
        Assert.StartsWith("Blocks cannot be added, changed or removed", exception.Message);
        Assert.False(File.Exists(GetFullPath("Notes.md")));
    }

    [Fact]
    public async Task WhenAFolderBelongsToAnotherStorage_ThenCreatingAMarkdownFileIsRefused()
    {
        // Arrange
        var folder = new VirtualFolder(Mock.Of<IStorageContainer>(), "Docs/");

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(
            () => folder.CreateMarkdownFileAsync("Notes.md", "# Notes", CancellationToken.None));
    }

    [Fact]
    public async Task WhenCreatingAMarkdownFileInTheRoot_ThenItIsWrittenAndAddedAsAPage()
    {
        // Arrange
        var storage = await ConnectAsync();

        // Act
        await storage.CreateMarkdownFileAsync("Notes.md", "# Notes", CancellationToken.None);

        // Assert
        Assert.Equal("# Notes", ReadFile("Notes.md"));
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);
        Assert.Equal("# Notes", markdown.Content);
        Assert.Equal("/Notes.md", markdown.FullPath);
        Assert.Contains(markdown.Children.Values.OfType<HtmlSegment>(), segment => segment.Html.Contains("Notes"));
    }

    [Fact]
    public async Task WhenAPassFollowsTheCreationOfAMarkdownFile_ThenThePageIsKeptAndNotLoadedAgain()
    {
        // Arrange
        var storage = await ConnectAsync();
        await storage.CreateMarkdownFileAsync("Notes.md", "# Notes", CancellationToken.None);
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);
        var children = markdown.Children;

        // Act
        await storage.ReconcileAsync();

        // Assert
        Assert.Same(markdown, storage.Children["Notes.md"]);
        Assert.Same(children, markdown.Children);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAPassThatNamesTheCreatedMarkdownFileFollows_ThenThePageIsKeptAndNotLoadedAgain(bool allNamed)
    {
        // Arrange
        var storage = await ConnectAsync();
        await storage.CreateMarkdownFileAsync("Notes.md", "# Notes", CancellationToken.None);
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);
        var children = markdown.Children;

        // Act: as after the event of the own write, which the recorded hash identifies.
        await storage.ReconcileAsync(new HashSet<string>(["Notes.md"], StringComparer.Ordinal), allNamed);

        // Assert
        Assert.Same(markdown, storage.Children["Notes.md"]);
        Assert.Same(children, markdown.Children);
    }

    [Fact]
    public async Task WhenAMarkdownFileIsCreatedInAFolderThatIsAFile_ThenTheMessageSaysSo()
    {
        // Arrange
        WriteFile("Notes.md", "# Notes");
        var storage = await ConnectAsync();

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => storage.CreateMarkdownFileAsync("Notes.md", "New.md", "# New", CancellationToken.None));
        Assert.StartsWith("'New.md' cannot be created: 'Notes.md' is a file and not a folder.", exception.Message);
    }

    [Fact]
    public async Task WhenAFileOfANonConfigurableTypeIsAskedToBeSavedAsConfiguration_ThenItIsNotWritten()
    {
        // Arrange
        WriteFile("Plan.testnote", "plain text");
        var storage = await ConnectAsync();
        var note = Assert.IsType<TestNoteFile>(storage.Children["Plan.testnote"]);

        // Act
        var isWritten = await storage.WriteConfigurationAsync(note, CancellationToken.None);

        // Assert
        Assert.False(isWritten);
        Assert.Equal("plain text", ReadFile("Plan.testnote"));
    }

    [Fact]
    public async Task WhenASubjectWritesItsPageWhileThePageIsReloadedAfterAWrite_ThenItsWriteFailsInsteadOfWaitingForever()
    {
        // Arrange
        WriteFile("Notes.md", ":: HomeBlaze.Storage.Tests.PageWritingSubject#writer Level=1\n::\n\nText.");
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);
        var writer = Assert.IsType<PageWritingSubject>(markdown.Children["writer"]);
        Exception? innerException = null;
        writer.WhenApplied = async () =>
            innerException = await Record.ExceptionAsync(() => markdown.ReplaceTextAsync("Text.", "Inner.", FixedPermissions.Unrestricted, CancellationToken.None));

        // Act - a save of the editor that changes the block, so that the reload inside the write applies it again.
        await markdown.WriteAsync(":: HomeBlaze.Storage.Tests.PageWritingSubject#writer Level=2\n::\n\nChanged.", CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(30));

        // Assert
        var exception = Assert.IsType<InvalidOperationException>(innerException);
        Assert.StartsWith("An operation of a storage was called from work that runs on the worker", exception.Message);
        Assert.EndsWith("Changed.", ReadFile("Notes.md"));
    }

    private static readonly string PageWithLayout = """
        # Plant

        :: HomeBlaze.Samples.Motor#motor Name=Motor TargetSpeed=1000
        ::

        Some text.

        :: HomeBlaze.Components.Card#info Title=Info
        Card text.
        ::
        """.ReplaceLineEndings("\n");

    [Theory]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.Card Title=New\nNew card.\n::")]
    [InlineData("Title=Info", "Title=Details Icon=Info")]
    [InlineData(":: HomeBlaze.Components.Card#info Title=Info\nCard text.\n::", "")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.TabLayout\n::: Tab Title=One\nFirst\n:::\n::: Tab Title=Two\nSecond\n:::\n::")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.FlowLayout MinWidth=200\n::: Item\nCell\n:::\n::")]
    [InlineData("Some text.", ":: {.note}\nSome text.\n::")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.Widget Path=motor\n::")]
    [InlineData("Card text.", "Card text.\n\n::: HomeBlaze.Components.Widget\n```json\n{ \"Path\": \"motor\" }\n```\n:::")]
    [InlineData("# Plant", "# Plant at {{ motor/CurrentSpeed | raw }}")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.ValueTile Path=motor/CurrentSpeed Label=Speed\n::")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.Indicator Path=motor/IsAtTargetSpeed\n::")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.Progress Path=motor/CurrentSpeed Maximum=3000\n::")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.ValueList\n::: Value Path=motor/CurrentSpeed Label=Speed\n:::\n::")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.ExpansionPanels\n::: Panel Title=More\nDetails\n:::\n::")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.Alert\nCareful.\n::")]
    [InlineData("Title=Info", "Title=Info Href=\"https://example.com/plant\"")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.GridLayout Rows=1 Columns=2\n::: Cell Row=0 Column=1\n:::: HomeBlaze.Components.Widget Path=motor\n::::\n:::\n::")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.CanvasLayout MinHeight=300\n::: Node X=20 Y=20\n:::: HomeBlaze.Components.Card Title=Note\n::::\n:::\n::")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.Gauge Path=motor/CurrentSpeed Maximum=3000\n::")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.Responsive From=Md\nWide windows only.\n::")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.SubjectTable Source=motor\n::: Column Property=CurrentSpeed Label=Speed\n:::\n::")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.History.Blazor.HistoryChart Range=6h\n::: Series Path=motor/CurrentSpeed Label=Speed\n:::\n::")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.History.Blazor.HistoryChart\n::: Series Path=motor/CurrentSpeed Color=\"#E4572E\"\n:::\n::")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.ValueMap#online\n::: Case Value=True Text=online\n:::\n::\n\n:: HomeBlaze.Components.ValueTile Path=motor/IsPowered Map=online\n::")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.ValueTile Path=motor/IsPowered Map=online\n::\n\n:: HomeBlaze.Components.ValueMap#online\n::: Case Value=True Text=online\n:::\n::")]
    public async Task WhenAPageEditChangesLayoutBlocks_ThenThePageIsWritten(string oldText, string newText)
    {
        // Arrange
        WriteFile("Plant.md", PageWithLayout);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Plant.md"]);

        // Act
        await markdown.ReplaceTextAsync(oldText, newText, FixedPermissions.Unrestricted, CancellationToken.None);

        // Assert
        Assert.Equal(PageWithLayout.Replace(oldText, newText), ReadFile("Plant.md"));
    }

    [Fact]
    public async Task WhenAPageEditMovesANamedCardAboveADevice_ThenThePageIsWritten()
    {
        // Arrange
        WriteFile("Plant.md", PageWithLayout);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Plant.md"]);
        var motor = markdown.Children["motor"];
        var content = """
            # Plant

            :: HomeBlaze.Components.Card#info Title=Info
            Card text.
            ::

            :: HomeBlaze.Samples.Motor#motor Name=Motor TargetSpeed=1000
            ::

            Some text.
            """.ReplaceLineEndings("\n");

        // Act
        await markdown.ReplaceContentAsync(content, FixedPermissions.Unrestricted, CancellationToken.None);

        // Assert
        Assert.Equal(content, ReadFile("Plant.md"));
        Assert.Same(motor, markdown.Children["motor"]);
    }

    [Theory]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.Widget Path=missing\n::", "leads to no existing subject")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.ValueTile Path=motor/CurrentSpeed Map=missing\n::", "leads to no existing subject")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Samples.Motor#other Name=Other\n::", "Only layout blocks can be added")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Storage.FluentStorageContainer#store StorageType=inmemory\n::", "Only layout blocks can be added")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.Card\n```json\n{ \"Title\": { \"$type\": \"HomeBlaze.Samples.Motor\" } }\n```\n::", "Only layout blocks can be added")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.Widget\n```json\n{ \"Path\": { \"$type\": \"HomeBlaze.Samples.Motor\" } }\n```\n::", "Only layout blocks can be added")]
    [InlineData("Some text.", "Some <b onclick=\"alert(1)\">text</b>.", "Only layout blocks can be added")]
    [InlineData("TargetSpeed=1000", "TargetSpeed=2000", "Only layout blocks can be added")]
    [InlineData(":: HomeBlaze.Samples.Motor#motor Name=Motor TargetSpeed=1000\n::\n", ":: HomeBlaze.Components.Card\n::: HomeBlaze.Samples.Motor#motor Name=Motor TargetSpeed=1000\n:::\n::\n", "Only layout blocks can be added")]
    [InlineData(":: HomeBlaze.Samples.Motor#motor Name=Motor TargetSpeed=1000\n::\n\n", "", "Only layout blocks can be added")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.Card Title=Info Password=x\n::", "Only layout blocks can be added")]
    [InlineData("Title=Info", "Title=Info Image=\"https://tracker.example.com/pixel.png\"", "Only layout blocks can be added")]
    [InlineData("Title=Info", "Title=Info Href=\"javascript:alert(1)\"", "Only layout blocks can be added")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.GridLayout\n::: Cell\n:::: HomeBlaze.Samples.Motor#other Name=Other\n::::\n:::\n::", "Only layout blocks can be added")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.GridLayout\n::: Cell\n```json\n{ \"Child\": { \"$type\": \"HomeBlaze.Components.Widget\", \"Path\": \"motor\" } }\n```\n:::\n::", "Only layout blocks can be added")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.GridLayout\n::: Cell\n:::: HomeBlaze.Components.Widget Path=missing\n::::\n:::\n::", "leads to no existing subject")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.CanvasLayout\n::: Node\n:::: HomeBlaze.Components.Card Title=Pixel Image=\"https://tracker.example.com/pixel.png\"\n::::\n:::\n::", "Only layout blocks can be added")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.Switch Path=motor/IsAtTargetSpeed\n::", "Only layout blocks can be added")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.Slider Path=motor/TargetSpeed\n::", "Only layout blocks can be added")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.OperationButton Path=motor/EmergencyStop\n::", "Only layout blocks can be added")]
    [InlineData("Some text.", "Speed {{ fast/Value }}.\n\n:: HomeBlaze.Components.CalculatedValue#fast Expression=\"motor/CurrentSpeed * 2\" Unit=Hertz\n::", "Only layout blocks can be added")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.SubjectTable Source=motor\n::: Column Property=CurrentSpeed Map=missing\n:::\n::", "leads to no existing subject")]
    public async Task WhenAPageEditChangesAnythingElse_ThenItIsRejected(string oldText, string newText, string expectedMessage)
    {
        // Arrange
        WriteFile("Plant.md", PageWithLayout);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Plant.md"]);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(() => markdown.ReplaceTextAsync(oldText, newText, FixedPermissions.Unrestricted, CancellationToken.None));
        Assert.Contains(expectedMessage, exception.Message);
        Assert.Equal(PageWithLayout, ReadFile("Plant.md"));
    }

    [Theory]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.Widget Path=motor\n::")]
    [InlineData("Some text.", "Some text.\n\n:: HomeBlaze.Components.GridLayout Rows=1 Columns=2\n::: Cell Row=0 Column=1\n:::: HomeBlaze.Components.Widget Path=motor\n::::\n:::\n::")]
    public async Task WhenALayoutBlockRefersToASubjectTheCallerIsNotShown_ThenItIsRejectedAsAMissingSubject(string oldText, string newText)
    {
        // Arrange
        WriteFile("Plant.md", PageWithLayout);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Plant.md"]);
        var permissions = new TestUserPermissions { NotReadable = [.. markdown.Children.Values.OfType<Samples.Motor>()] };

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(() => markdown.ReplaceTextAsync(oldText, newText, permissions, CancellationToken.None));
        Assert.Contains("leads to no existing subject", exception.Message);
        Assert.Equal(PageWithLayout, ReadFile("Plant.md"));
    }

    [Fact]
    public async Task WhenTheCallerMayDoNothing_ThenReplacingTheContentIsRefusedAndNothingIsWritten()
    {
        // Arrange
        WriteFile("Notes.md", "# Heading");
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => markdown.ReplaceContentAsync("# Rewritten", FixedPermissions.DenyAll, CancellationToken.None));
        Assert.Equal(NotEditableMessage, exception.Message);
        Assert.Equal("# Heading", markdown.Content);
        Assert.Equal("# Heading", ReadFile("Notes.md"));
    }

    [Fact]
    public async Task WhenTheCallerMayNotRunReplaceText_ThenReplacingTextIsRefusedAndNothingIsWritten()
    {
        // Arrange
        WriteFile("Notes.md", "# Heading");
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);
        var replaceText = markdown.TryGetMethodMember(nameof(MarkdownFile.ReplaceTextAsync))!;

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => markdown.ReplaceTextAsync("Heading", "Rewritten", new TestUserPermissions { CannotInvoke = { replaceText } }, CancellationToken.None));
        Assert.Equal(NotEditableMessage, exception.Message);
        Assert.Equal("# Heading", markdown.Content);
        Assert.Equal("# Heading", ReadFile("Notes.md"));
    }

    [Fact]
    public async Task WhenExecuteOnReplaceContentIsTakenAwayAfterASave_ThenTheNextReplaceContentIsRefused()
    {
        // Arrange
        WriteFile("Notes.md", "# Heading");
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);
        var permissions = new TestUserPermissions();
        await markdown.ReplaceContentAsync("# First save", permissions, CancellationToken.None);
        permissions.CannotInvoke.Add(markdown.TryGetMethodMember(nameof(MarkdownFile.ReplaceContentAsync))!);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => markdown.ReplaceContentAsync("# Second save", permissions, CancellationToken.None));
        Assert.Equal(NotEditableMessage, exception.Message);
        Assert.Equal("# First save", ReadFile("Notes.md"));
    }

    [Fact]
    public async Task WhenACallerCannotReadTheContent_ThenReplaceTextIsRefusedWithoutRevealingIt()
    {
        // Arrange
        WriteFile("Notes.md", "# Heading");
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);
        var content = markdown.TryGetRegisteredSubject()!.TryGetProperty(nameof(MarkdownFile.Content))!;
        var permissions = new TestUserPermissions { CannotRead = { content } };

        // Act
        var present = await Assert.ThrowsAsync<ArgumentException>(
            () => markdown.ReplaceTextAsync("Heading", "Rewritten", permissions, CancellationToken.None));
        var absent = await Assert.ThrowsAsync<ArgumentException>(
            () => markdown.ReplaceTextAsync("Missing", "Rewritten", permissions, CancellationToken.None));
        var replaced = await Assert.ThrowsAsync<ArgumentException>(
            () => markdown.ReplaceContentAsync("# Rewritten", permissions, CancellationToken.None));

        // Assert
        Assert.Equal(NotEditableMessage, present.Message);
        Assert.Equal(NotEditableMessage, absent.Message);
        Assert.Equal(NotEditableMessage, replaced.Message);
        Assert.Equal("# Heading", ReadFile("Notes.md"));
    }

    [Theory]
    [InlineData(nameof(MarkdownFile.ReplaceContentAsync))]
    [InlineData(nameof(MarkdownFile.ReplaceTextAsync))]
    public async Task WhenAnonymousWithOperatorRunsReplaceContent_ThenItIsRefused(string methodName)
    {
        // Arrange
        WriteFile("Notes.md", "# Heading");
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);
        using var service = new AuthorizationService(((IInterceptorSubject)storage).Context, () => storage);
        var visitor = PrincipalPermissions.Create(service, [BuiltInRoles.OperatorName], PrincipalKind.Anonymous, isAdministrator: false);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(() => methodName == nameof(MarkdownFile.ReplaceContentAsync)
            ? markdown.ReplaceContentAsync("# Rewritten", visitor, CancellationToken.None)
            : markdown.ReplaceTextAsync("Heading", "Rewritten", visitor, CancellationToken.None));
        Assert.Equal(NotEditableMessage, exception.Message);
        Assert.False(visitor.CanInvoke(markdown.TryGetMethodMember(methodName)!));
        Assert.Equal("# Heading", ReadFile("Notes.md"));
    }

    [Fact]
    public async Task WhenAnOperatorReplacesTextAndLayout_ThenItSucceeds()
    {
        // Arrange
        WriteFile("Plant.md", PageWithLayout);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Plant.md"]);
        using var service = new AuthorizationService(((IInterceptorSubject)storage).Context, () => storage);
        var person = PrincipalPermissions.Create(service, [BuiltInRoles.OperatorName], PrincipalKind.Person, isAdministrator: false);

        // Act
        await markdown.ReplaceTextAsync("Some text.", "Changed text.", person, CancellationToken.None);
        await markdown.ReplaceTextAsync("Title=Info", "Title=Details", person, CancellationToken.None);

        // Assert
        Assert.False(person.IsFullAdministrator);
        Assert.Equal(PageWithLayout.Replace("Some text.", "Changed text.").Replace("Title=Info", "Title=Details"), ReadFile("Plant.md"));
    }

    private static readonly string PageWithNestedDevices = """
        # Plant

        :: HomeBlaze.Samples.Motor#kitchen Name=Kitchen
        ::

        :: HomeBlaze.Components.FlowLayout#flow MinWidth=240
        ::: Item
        :::: HomeBlaze.Samples.Motor#flowmotor Name=FlowMotor
        ::::
        :::
        ::

        :: HomeBlaze.Components.Card#card Title=Card
        Body.

        ::: Footer
        :::: HomeBlaze.Samples.Motor#footmotor Name=FootMotor
        ::::
        :::
        ::

        :: HomeBlaze.Components.TabLayout#tabs
        ::: Tab Title=One
        First
        :::
        ::: Tab Title=Two
        :::: HomeBlaze.Samples.Motor#tabmotor Name=TabMotor
        ::::
        :::
        ::

        :: HomeBlaze.Components.Card#plain Title=Plain
        ::: HomeBlaze.Samples.Motor Name=Unnamed
        :::
        ::

        End.
        """.ReplaceLineEndings("\n");

    private static readonly string[] NestedDeviceNames = ["kitchen", "flowmotor", "footmotor", "tabmotor"];

    [Theory]
    // A name that another block has, or that has the shape of the key of a block without a name.
    [InlineData("End.", "End.\n\n:: HomeBlaze.Components.Card#kitchen Title=Kitchen\n::", "is used by another block")]
    [InlineData("# Plant\n", "# Plant\n\n:: HomeBlaze.Components.Card#kitchen Title=Kitchen\n::\n", "is used by another block")]
    [InlineData("End.", "End.\n\n:: HomeBlaze.Components.Card#Motor_5 Title=Shape\n::", "has the shape of a key")]
    [InlineData("End.", "End.\n\n:: HomeBlaze.Components.Card#Html_note Title=Shape\n::", "has the shape of a key")]
    [InlineData("End.", "End.\n\n:: HomeBlaze.Components.Card#Expression_note Title=Shape\n::", "has the shape of a key")]
    // A value in a json block that does not fit its property.
    [InlineData(":: HomeBlaze.Components.Card#card Title=Card\n", ":: HomeBlaze.Components.Card#card\n```json\n{ \"Title\": 5 }\n```\n", "would show a layout block as an error")]
    [InlineData(":: HomeBlaze.Components.Card#card Title=Card\n", ":: HomeBlaze.Components.Card#card\n```json\n{ \"Title\": true }\n```\n", "would show a layout block as an error")]
    [InlineData("::: Tab Title=Two\n", "::: Tab\n```json\n{ \"Title\": 5 }\n```\n", "would show a layout block as an error")]
    [InlineData("MinWidth=240\n", "\n```json\n{ \"MinWidth\": \"abc\" }\n```\n", "would show a layout block as an error")]
    [InlineData("MinWidth=240\n", "\n```json\n{ \"MinWidth\": null }\n```\n", "would show a layout block as an error")]
    [InlineData("MinWidth=240\n", "\n```json\n{ \"MinWidth\": 1.5 }\n```\n", "would show a layout block as an error")]
    // A layout block around a device that would be shown as an error.
    [InlineData("MinWidth=240", "MinWidth=abc", "would show a layout block as an error")]
    [InlineData("::::\n:::\n::\n\n:: HomeBlaze.Components.Card#card", "::::\n:::\nLoose text\n::\n\n:: HomeBlaze.Components.Card#card", "would show a layout block as an error")]
    [InlineData("Body.\n", "Body.\n\n::: Footer\nSecond footer\n:::\n", "Only layout blocks can be added")]
    [InlineData("::: Footer\n:::: HomeBlaze.Samples.Motor#footmotor", "::: Footer\nFirst footer\n:::\n::: Footer\n:::: HomeBlaze.Samples.Motor#footmotor", "Only layout blocks can be added")]
    [InlineData("::: Tab Title=One\nFirst\n:::\n", "Loose text\n::: Tab Title=One\nFirst\n:::\n", "would show a layout block as an error")]
    // A change of the layout that the parse would key differently.
    [InlineData("::: Footer\n:::: HomeBlaze.Samples.Motor#footmotor", "::: HomeBlaze.Components.Card Title=Moved\n:::: HomeBlaze.Samples.Motor#footmotor", "Only layout blocks can be added")]
    [InlineData("::: Tab Title=One", "::: Tab#one Title=One", "Only layout blocks can be added")]
    public async Task WhenALayoutChangeWouldDetachOrRecreateADeviceInside_ThenItIsRejectedAndTheDevicesAreKept(
        string oldText, string newText, string expectedMessage)
    {
        // Arrange
        WriteFile("Plant.md", PageWithNestedDevices);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Plant.md"]);
        var devices = GetNamedSubjects(markdown);

        // Act
        var exception = await Assert.ThrowsAsync<ArgumentException>(() => markdown.ReplaceTextAsync(oldText, newText, FixedPermissions.Unrestricted, CancellationToken.None));

        // Assert
        Assert.Contains(expectedMessage, exception.Message);
        Assert.Equal(PageWithNestedDevices, ReadFile("Plant.md"));
        AssertSameSubjects(devices, GetNamedSubjects(markdown));
    }

    [Fact]
    public async Task WhenThePageAlreadyUsesANameTwice_ThenALayoutEditIsRejectedAndTheDevicesAreKept()
    {
        // Arrange
        const string content = "# Plant\n\n:: HomeBlaze.Samples.Motor#kitchen Name=First\n::\n\n:: HomeBlaze.Samples.Motor#kitchen Name=Second\n::\n\nEnd.";
        WriteFile("Plant.md", content);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Plant.md"]);
        var kitchen = ((IPathScope)markdown).TryGetNamedSubject("kitchen");

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(() => markdown.ReplaceTextAsync(
            "End.", "End.\n\n:: HomeBlaze.Components.Card Title=New\n::", FixedPermissions.Unrestricted, CancellationToken.None));
        Assert.Contains("already uses a name or a key twice", exception.Message);
        Assert.Equal(content, ReadFile("Plant.md"));
        Assert.NotNull(kitchen);
        Assert.Same(kitchen, ((IPathScope)markdown).TryGetNamedSubject("kitchen"));
    }

    [Theory]
    [InlineData("End.", "End.\n\n:: HomeBlaze.Components.Card#notes Title=Notes\nNotes.\n::")]
    [InlineData("Title=Card", "Title=\"Renamed card\"")]
    [InlineData("::::\n:::\n::\n\n:: HomeBlaze.Components.Card#card", "::::\n:::\n::: Item\nAnother item\n:::\n::\n\n:: HomeBlaze.Components.Card#card")]
    [InlineData("::::\n:::\n::\n\n:: HomeBlaze.Components.Card#plain", "::::\n:::\n::: Tab#three Title=Three\nThird\n:::\n::\n\n:: HomeBlaze.Components.Card#plain")]
    [InlineData(":::\n::\n\nEnd.", ":::\n\n::: Footer\nA footer after the device\n:::\n::\n\nEnd.")]
    [InlineData("Title=Plain\n", "Title=Plain\nText before the device.\n\n")]
    [InlineData("# Plant\n", "# Plant\n\n:: {.note}\nA styled note.\n::\n")]
    public async Task WhenALayoutChangeKeepsTheKeysOfTheDevicesInside_ThenItIsWrittenAndTheDevicesAreKept(string oldText, string newText)
    {
        // Arrange
        WriteFile("Plant.md", PageWithNestedDevices);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Plant.md"]);
        var devices = GetNamedSubjects(markdown);
        var unnamed = GetUnnamedMotor(markdown);

        // Act
        await markdown.ReplaceTextAsync(oldText, newText, FixedPermissions.Unrestricted, CancellationToken.None);

        // Assert
        Assert.Equal(PageWithNestedDevices.Replace(oldText, newText), ReadFile("Plant.md"));
        AssertSameSubjects(devices, GetNamedSubjects(markdown));
        Assert.Same(unnamed, GetUnnamedMotor(markdown));
    }

    private static Dictionary<string, IInterceptorSubject?> GetNamedSubjects(MarkdownFile markdown) =>
        NestedDeviceNames.ToDictionary(name => name, name => ((IPathScope)markdown).TryGetNamedSubject(name));

    private static void AssertSameSubjects(Dictionary<string, IInterceptorSubject?> expected, Dictionary<string, IInterceptorSubject?> actual)
    {
        foreach (var (name, subject) in expected)
        {
            Assert.NotNull(subject);
            Assert.Same(subject, actual[name]);
        }
    }

    private static Samples.Motor GetUnnamedMotor(MarkdownFile markdown)
    {
        var card = Assert.IsType<Components.Card>(((IPathScope)markdown).TryGetNamedSubject("plain"));
        return Assert.Single(Assert.IsType<MarkdownFragment>(card.Content).Children.Values.OfType<Samples.Motor>());
    }

    [Theory]
    // A block of a type that is not installed, and a block whose value does not fit its property, have no subject, so
    // the view hides their whole json block.
    [InlineData("HomeBlaze.Missing.Device", "{ \"Host\": \"x\" }")]
    [InlineData("HomeBlaze.Samples.Motor", "{ \"TargetSpeed\": \"abc\" }")]
    public async Task WhenAPageHasABlockWhoseJsonIsHiddenAsAWhole_ThenALayoutEditIsWrittenAndKeepsTheBlock(string type, string json)
    {
        // Arrange
        var content = $"# P\n\n:: {type}#dev\n```json\n{json}\n```\n::\n\n:: HomeBlaze.Components.Card#c Title=A\n::";
        WriteFile("Plant.md", content);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Plant.md"]);
        Assert.Contains("```json\n***\n```", markdown.ReadRawContent()!);

        // Act
        await markdown.ReplaceTextAsync("Title=A", "Title=B", FixedPermissions.Unrestricted, CancellationToken.None);

        // Assert
        Assert.Equal(content.Replace("Title=A", "Title=B"), ReadFile("Plant.md"));
    }

    [Theory]
    [InlineData("{ \"Host\": \"y\" }")]
    [InlineData("{ \"Other\": \"x\" }")]
    [InlineData("{ }")]
    public async Task WhenALayoutEditChangesABlockWhoseJsonIsHiddenAsAWhole_ThenItIsRejected(string newJson)
    {
        // Arrange
        const string content = "# P\n\n:: HomeBlaze.Missing.Device#dev\n```json\n{ \"Host\": \"x\" }\n```\n::\n\n:: HomeBlaze.Components.Card#c Title=A\n::";
        WriteFile("Plant.md", content);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Plant.md"]);
        var view = markdown.ReadRawContent()!;

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(() => markdown.ReplaceContentAsync(
            view.Replace("***", newJson).Replace("Title=A", "Title=B"), FixedPermissions.Unrestricted, CancellationToken.None));
        Assert.Contains("Only layout blocks can be added", exception.Message);
        Assert.Contains("references to existing subjects that the roles let the caller read", exception.Message);
        Assert.Equal(content, ReadFile("Plant.md"));
    }

    private static readonly string PageWithDanglingReferences = """
        # Plant

        :: HomeBlaze.Components.Widget Path=gone
        ::

        :: HomeBlaze.Components.GridLayout#grid Rows=1 Columns=2
        ::: Cell Row=0 Column=1
        :::: HomeBlaze.Components.Widget Path=lost
        ::::
        :::
        ::

        :: HomeBlaze.Components.ValueList#values
        ::: Value Label=Speed Map=lostmap
        :::
        ::

        :: HomeBlaze.Components.Card#info Title=Info
        ::
        """.ReplaceLineEndings("\n");

    [Theory]
    [InlineData("Title=Info", "Title=Details")]
    [InlineData("Rows=1 Columns=2", "Rows=1 Columns=3")]
    [InlineData("::: Value Label=Speed Map=lostmap\n:::\n", "::: Value Label=Speed Map=lostmap\n:::\n::: Value Label=Other\n:::\n")]
    public async Task WhenThePageAlreadyHasDanglingReferences_ThenALayoutEditThatKeepsThemIsWritten(string oldText, string newText)
    {
        // Arrange
        WriteFile("Plant.md", PageWithDanglingReferences);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Plant.md"]);

        // Act
        await markdown.ReplaceTextAsync(oldText, newText, FixedPermissions.Unrestricted, CancellationToken.None);

        // Assert
        Assert.Equal(PageWithDanglingReferences.Replace(oldText, newText), ReadFile("Plant.md"));
    }

    [Theory]
    [InlineData("Path=gone\n", "Path=missing\n")]
    [InlineData("Path=lost\n", "Path=missing\n")]
    [InlineData("# Plant\n", "# Plant\n\n:: HomeBlaze.Components.Widget Path=gone\n::\n")]
    [InlineData("Map=lostmap\n", "Map=missing\n")]
    [InlineData("::: Value Label=Speed Map=lostmap\n:::\n", "::: Value Label=Speed Map=lostmap\n:::\n::: Value Label=New Map=missing\n:::\n")]
    public async Task WhenALayoutEditAddsOrChangesADanglingReference_ThenItIsRejected(string oldText, string newText)
    {
        // Arrange
        WriteFile("Plant.md", PageWithDanglingReferences);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Plant.md"]);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(() => markdown.ReplaceTextAsync(oldText, newText, FixedPermissions.Unrestricted, CancellationToken.None));
        Assert.Contains("leads to no existing subject", exception.Message);
        Assert.Equal(PageWithDanglingReferences, ReadFile("Plant.md"));
    }

    [Fact]
    public async Task WhenAPageEditAddsTextBeforeAnUnnamedDevice_ThenItIsRejected()
    {
        // Arrange
        const string content = "# Plant\n\n:: HomeBlaze.Samples.Motor Name=Unnamed\n::\n";
        WriteFile("Plant.md", content);
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Plant.md"]);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(() => markdown.ReplaceTextAsync(
            "# Plant", "# Plant\n\n:: HomeBlaze.Components.Card Title=New\n::", FixedPermissions.Unrestricted, CancellationToken.None));
        Assert.Equal(content, ReadFile("Plant.md"));
    }

    [Fact]
    public async Task WhenTheStorageIsAskedToSaveTheConfigurationOfAPage_ThenItDoesNotWriteThePage()
    {
        // Arrange
        WriteFile("Notes.md", "# Notes");
        var storage = await ConnectAsync();
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);

        // Act
        var isWritten = await storage.WriteConfigurationAsync(markdown, CancellationToken.None);

        // Assert
        Assert.False(isWritten);
        Assert.Equal("# Notes", ReadFile("Notes.md"));
    }

    [Fact]
    public async Task WhenCreatingAMarkdownFileInAFolder_ThenItIsAddedToTheFolderAndCanBeEdited()
    {
        // Arrange
        WriteFile("Docs/Existing.md", "# Existing");
        var storage = await ConnectAsync();
        var folder = Assert.IsType<VirtualFolder>(storage.Children["Docs"]);

        // Act
        await folder.CreateMarkdownFileAsync("Notes.MD", "# Notes", CancellationToken.None);
        var markdown = Assert.IsType<MarkdownFile>(Assert.IsType<VirtualFolder>(storage.Children["Docs"]).Children["Notes.MD"]);
        await markdown.ReplaceTextAsync("# Notes", "# Changed", FixedPermissions.Unrestricted, CancellationToken.None);

        // Assert
        Assert.Equal("/Docs/Notes.MD", markdown.FullPath);
        Assert.Equal("# Changed", ReadFile("Docs/Notes.MD"));
        Assert.Equal("# Changed", markdown.Content);
        Assert.True(Assert.IsType<VirtualFolder>(storage.Children["Docs"]).Children.ContainsKey("Existing.md"));
    }

    [Fact]
    public async Task WhenTheFileAlreadyExists_ThenCreatingItIsRejectedAndTheFileIsUnchanged()
    {
        // Arrange
        WriteFile("Docs/Notes.md", "# Original");
        var storage = await ConnectAsync();
        var folder = Assert.IsType<VirtualFolder>(storage.Children["Docs"]);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => folder.CreateMarkdownFileAsync("Notes.md", "# Replaced", CancellationToken.None));
        Assert.Contains("already exists", exception.Message);
        Assert.Equal("# Original", ReadFile("Docs/Notes.md"));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("notes")]
    [InlineData("notes.txt")]
    [InlineData("notes.json")]
    [InlineData("notes.markdown")]
    [InlineData(".md")]
    [InlineData(".hidden.md")]
    [InlineData("~notes.md")]
    [InlineData("notes.tmp.md")]
    [InlineData(" notes.md")]
    [InlineData("notes.md ")]
    [InlineData("notes.md.")]
    [InlineData("Docs/notes.md")]
    [InlineData("../notes.md")]
    [InlineData("..\\notes.md")]
    [InlineData("no:tes.md")]
    [InlineData("no*tes.md")]
    [InlineData("no\ntes.md")]
    [InlineData("no\u200Btes.md")]
    [InlineData("notes\u202Edm.txt.md")]
    public async Task WhenTheNameIsNotAPlainMarkdownFileName_ThenCreatingTheFileIsRejected(string name)
    {
        // Arrange
        var storage = await ConnectAsync();

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(
            () => storage.CreateMarkdownFileAsync(name, "# Notes", CancellationToken.None));
        Assert.Empty(storage.Children);
        Assert.Empty(_directory.EnumerateFileSystemInfos());
    }

    [Fact]
    public async Task WhenTheContentOfANewFileExceedsTheSizeLimit_ThenCreatingItIsRejected()
    {
        // Arrange
        var storage = await ConnectAsync();

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(
            () => storage.CreateMarkdownFileAsync("Notes.md", new string('a', MarkdownFile.MaxContentSize + 1), CancellationToken.None));
        Assert.False(File.Exists(GetFullPath("Notes.md")));
    }

    [Fact]
    public async Task WhenTheStorageIsInMemory_ThenAMarkdownFileCanBeCreatedAndEdited()
    {
        // Arrange
        var storage = await ConnectAsync(storageType: "inmemory");

        // Act
        await storage.CreateMarkdownFileAsync("Notes.md", "# Notes", CancellationToken.None);
        var markdown = Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);
        await markdown.ReplaceContentAsync("# Replaced", FixedPermissions.Unrestricted, CancellationToken.None);

        // Assert
        Assert.Equal("# Replaced", markdown.Content);
    }

    [Fact]
    public async Task WhenPagesAndFoldersAreInTheGraph_ThenTheWriteOperationsAreRegisteredWithoutConfirmation()
    {
        // Arrange
        WriteFile("Docs/Notes.md", "# Notes");

        // Act
        var storage = await ConnectAsync();
        var folder = Assert.IsType<VirtualFolder>(storage.Children["Docs"]);
        var markdown = Assert.IsType<MarkdownFile>(folder.Children["Notes.md"]);

        // Assert
        AssertOperation(markdown, "ReplaceContent", "Replace Content", "content");
        AssertOperation(markdown, "ReplaceText", "Replace Text", "oldText", "newText");
        AssertOperation(folder, "CreateMarkdownFile", "Create Markdown File", "name", "content");
        AssertOperation(storage, "CreateMarkdownFile", "Create Markdown File", "name", "content");
    }

    private static void AssertOperation(IInterceptorSubject subject, string name, string title, params string[] parameterNames)
    {
        var method = Assert.IsType<MethodMetadata>(subject.TryGetRegisteredSubject()!.TryGetProperty(name)!.GetValue());
        Assert.Equal(MethodKind.Operation, method.Kind);
        Assert.Equal(title, method.Title);
        Assert.False(method.RequiresConfirmation);
        Assert.False(string.IsNullOrEmpty(method.Description));
        Assert.Equal(parameterNames, method.Parameters.Where(parameter => parameter.RequiresInput).Select(parameter => parameter.Name));
        Assert.All(method.Parameters.Where(parameter => parameter.RequiresInput), parameter => Assert.Equal(typeof(string), parameter.Type));
    }

    private FluentStorageContainer CreateStorage(string storageType = "disk")
    {
        var services = CreateServices(out var context);
        var serviceProvider = services.BuildServiceProvider();
        var storage = new FluentStorageContainer(
            serviceProvider.GetRequiredService<SubjectTypeRegistry>(),
            serviceProvider.GetRequiredService<ConfigurableSubjectSerializer>(),
            serviceProvider)
        {
            StorageType = storageType,
            ConnectionString = _directory.FullName,
            EnableFileWatching = false
        };

        ((IInterceptorSubject)storage).Context.AddFallbackContext(context);
        _storages.Add(storage);
        return storage;
    }

    private async Task<FluentStorageContainer> ConnectAsync(string storageType = "disk")
    {
        var storage = CreateStorage(storageType);
        await storage.ConnectAsync(CancellationToken.None);
        return storage;
    }

    private static ServiceCollection CreateServices(out IInterceptorSubjectContext context)
    {
        var typeProvider = new TypeProvider();
        typeProvider.AddAssembly(typeof(FluentStorageContainer).Assembly);
        typeProvider.AddAssembly(typeof(Samples.Motor).Assembly);
        typeProvider.AddAssembly(typeof(Components.Card).Assembly);
        typeProvider.AddAssembly(typeof(History.Blazor.HistoryChart).Assembly);
        typeProvider.AddAssembly(typeof(MarkdownFileWriteTests).Assembly);

        var services = new ServiceCollection();
        context = SubjectContextFactory.Create(services);
        services.AddSingleton(typeProvider);
        services.AddSingleton(new SubjectTypeRegistry(typeProvider));
        services.AddSingleton(context);
        services.AddSingleton<SubjectFactory>();
        services.AddSingleton<ConfigurableSubjectSerializer>();
        services.AddSingleton<EventBus>();
        services.AddSingleton<RootManager>();
        services.AddSingleton(sp => new SubjectPathResolver(sp.GetRequiredService<IInterceptorSubjectContext>(), () => sp.GetRequiredService<RootManager>().Root));
        services.AddSingleton<MarkdownContentParser>();
        return services;
    }

    private string GetFullPath(string relativePath)
        => Path.Combine(_directory.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));

    private void WriteFile(string relativePath, string content)
    {
        var fullPath = GetFullPath(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
    }

    private string ReadFile(string relativePath) => File.ReadAllText(GetFullPath(relativePath));

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await StorageCleanup.DisposeAsync(_storages);
        await StorageCleanup.DeleteAsync(_directory);
    }

    /// <summary>A stream whose reads wait until <see cref="Open"/> is called.</summary>
    private sealed class GatedStream(byte[] content) : MemoryStream(content, writable: false)
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Started => _started.Task;

        public void Open() => _gate.TrySetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            _started.TrySetResult();
            await _gate.Task.WaitAsync(cancellationToken);
            return await base.ReadAsync(buffer, cancellationToken);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count)
        {
            _started.TrySetResult();
            _gate.Task.Wait();
            return base.Read(buffer, offset, count);
        }

        public override int Read(Span<byte> buffer)
        {
            _started.TrySetResult();
            _gate.Task.Wait();
            return base.Read(buffer);
        }
    }
}

/// <summary>A subject on a page that runs <see cref="WhenApplied"/> when the page applies its configuration.</summary>
[InterceptorSubject]
public partial class PageWritingSubject : IConfigurable
{
    [Configuration]
    public partial int Level { get; set; }

    public Func<Task>? WhenApplied { get; set; }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => WhenApplied?.Invoke() ?? Task.CompletedTask;
}

/// <summary>A file type that is neither configurable nor a document.</summary>
[InterceptorSubject]
[FileExtension(".testnote")]
public partial class TestNoteFile
{
    public TestNoteFile(IStorageContainer storage, string fullPath)
    {
        Storage = storage;
        FullPath = fullPath;
    }

    public IStorageContainer Storage { get; }

    public string FullPath { get; }
}
