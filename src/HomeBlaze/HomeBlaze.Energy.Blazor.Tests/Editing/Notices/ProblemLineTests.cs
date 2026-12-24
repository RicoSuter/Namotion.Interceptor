using Bunit;
using HomeBlaze.Energy.Blazor.Editing;
using HomeBlaze.Energy.Blazor.Tests.Testing;

namespace HomeBlaze.Energy.Blazor.Tests.Editing.Notices;

/// <summary>The one line below the settings that says what keeps them from being saved.</summary>
public class ProblemLineTests
{
    private const string Line = "energy-edit-problems";

    [Fact]
    public async Task WhenNothingIsWrong_ThenTheLineIsStillThere()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();

        // Act
        await using var host = new EditorTestHost(installation);

        // Assert: it keeps its place, so that nothing moves with the first mistake.
        Assert.Equal("Nothing to correct", host.Editor.Text(Line));
    }

    [Fact]
    public async Task WhenSeveralThingsAreNeeded_ThenThoseOfTheShownSectionComeFirst()
    {
        // Arrange
        await using var host = new EditorTestHost(new TestInstallation());

        // Act
        var (house, hasIntro) = (host.Editor.Text(Line), host.Editor.FindAllById("energy-edit-intro").Count);
        await host.ClickAsync("energy-edit-tab-prices");
        var prices = host.Editor.Text(Line);
        var problems = host.GetProblems();
        await host.ClickAsync("energy-edit-tab-general");

        // Assert: what the dialog is about is only said at the start.
        Assert.Equal("Still needed: Solar power and 5 more", house);
        Assert.Equal("Still needed: What you pay and 5 more", prices);
        Assert.Equal(["What you pay", "What you get", "Solar power"], problems.Take(3));
        Assert.Equal("Still needed: Solar power and 5 more", host.Editor.Text(Line));
        Assert.Equal((1, 0), (hasIntro, host.Editor.FindAllById("energy-edit-intro").Count));
    }

    [Fact]
    public async Task WhenSomethingIsWrong_ThenItComesBeforeWhatIsNeeded()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        await using var host = new EditorTestHost(installation);

        // Act
        await host.TypeAsync(EditSection.Prices, "ImportPrice", "");
        var missing = host.Editor.Text(Line);
        await host.TypeAsync(EditSection.Prices, "ExportPrice", "a");
        await host.TypeAsync(EditSection.House, "Capacity", "b");

        // Assert: the house is shown, so its mistake is the first one.
        Assert.Equal("Still needed: What you pay", missing);
        Assert.Equal("To correct: Size and 2 more", host.Editor.Text(Line));
        Assert.Equal(["Size", "What you get", "What you pay"], host.GetProblems());
    }

    [Fact]
    public async Task WhenAnItemOfTheListIsChosen_ThenItsFieldGetsTheFocusAndTheListCloses()
    {
        // Arrange
        await using var host = new EditorTestHost(new TestInstallation());
        var isHidden = IsListHidden();

        // Act
        await host.ClickAsync("energy-edit-more-problems");
        var isOpen = !IsListHidden();
        await host.ClickAsync("energy-edit-problem", index: 4);

        // Assert
        Assert.Equal((true, true, true), (isHidden, isOpen, IsListHidden()));
        Assert.Equal(host.FindInput(EditSection.Prices, "ImportPrice").Id, host.FocusedFields.Last());
        Assert.Equal("Your prices", host.Editor.Find("section:not([hidden])").GetAttribute("aria-label"));

        bool IsListHidden() => host.Editor.Find("[data-testid=energy-edit-problem-list]").HasAttribute("hidden");
    }

    [Fact]
    public async Task WhenTheFirstItemIsChosenInTheLine_ThenItsFieldGetsTheFocus()
    {
        // Arrange
        await using var host = new EditorTestHost(new TestInstallation());

        // Act
        await host.ClickAsync("energy-edit-first-problem");

        // Assert
        Assert.Equal(host.FindInput(EditSection.House, "Path", index: 1).Id, host.FocusedFields.Last());
    }
}
