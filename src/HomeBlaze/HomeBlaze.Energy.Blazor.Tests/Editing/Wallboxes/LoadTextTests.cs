using HomeBlaze.Energy.Blazor.Editing.Drafts;
using HomeBlaze.Energy.Blazor.Editing.Wallboxes;
using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Blazor.Tests.Editing.Wallboxes;

public class LoadTextTests
{
    // Each group has the first letters of the modes of its wallboxes: Optimize, Normal, Fast and off as "-".
    [Theory]
    [InlineData("O", "Gets all the spare sun")]
    [InlineData("OO", "They share the sun evenly")]
    [InlineData("O O", "Gets the sun first|Gets what is left")]
    [InlineData("O OO O", "Gets the sun first|Comes next. They share the sun evenly|Gets what is left")]
    [InlineData("O N", "Gets all the spare sun|Does not wait for the sun")]
    [InlineData("F O O", "Does not wait for the sun|Gets the sun first|Gets what is left")]
    [InlineData("ON -", "Gets all the spare sun|Does not charge")]
    [InlineData("N- -", "Does not wait for the sun|Does not charge")]
    public void WhenWallboxesAreGrouped_ThenTheTitlesSayWhatTheyGetFromTheSun(string groups, string expected)
    {
        // Arrange
        var loads = groups.Split(' ')
            .Select(IReadOnlyList<ChargerLoadDraft> (group) => [.. group.Select(mode => new ChargerLoadDraft("Car") { Mode = GetMode(mode) })])
            .ToArray();

        // Act
        var titles = LoadText.GetGroupTitles(loads);

        // Assert
        Assert.Equal(expected.Split('|'), titles);
    }

    private static FlexibleLoadMode GetMode(char mode) => mode switch
    {
        'O' => FlexibleLoadMode.Optimize,
        'N' => FlexibleLoadMode.Normal,
        'F' => FlexibleLoadMode.Fast,
        _ => FlexibleLoadMode.Off
    };
}
