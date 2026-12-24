using HomeBlaze.Energy.Blazor.Editing.Drafts;
using HomeBlaze.Energy.Blazor.Editing.Wallboxes;

namespace HomeBlaze.Energy.Blazor.Tests.Editing.Wallboxes;

public class LoadRankingTests
{
    // Each text is the numbers of the wallboxes A, B, C and D.
    [Theory]
    [InlineData("1", "A", "1")]
    [InlineData("1 1", "A", "1 2")]
    [InlineData("1 1", "B", "2 1")]
    [InlineData("1 2", "B", "1 1")]
    [InlineData("1 2", "A", "1 2")]
    [InlineData("1 1 2", "B", "2 1 3")]
    [InlineData("1 5 5", "C", "1 6 5")]
    [InlineData("1 5 9", "C", "1 5 5")]
    [InlineData("-3 2 2", "B", "-3 2 3")]
    [InlineData("3 3 3 4", "D", "3 3 3 3")]
    public void WhenAWallboxMovesUp_ThenItComesBeforeItsGroupOrJoinsTheOneBefore(string before, string name, string after)
    {
        // Arrange
        var loads = Create(before);

        // Act
        LoadRanking.MoveUp(loads, Find(loads, name));

        // Assert
        Assert.Equal(after, Describe(loads));
    }

    [Theory]
    [InlineData("1", "A", "1")]
    [InlineData("1 1", "B", "1 2")]
    [InlineData("1 2", "A", "2 2")]
    [InlineData("1 2", "B", "1 2")]
    [InlineData("1 1 2", "A", "2 1 3")]
    [InlineData("1 1 5", "A", "2 1 5")]
    public void WhenAWallboxMovesDown_ThenItComesAfterItsGroupOrJoinsTheOneAfter(string before, string name, string after)
    {
        // Arrange
        var loads = Create(before);

        // Act
        LoadRanking.MoveDown(loads, Find(loads, name));

        // Assert
        Assert.Equal(after, Describe(loads));
    }

    [Theory]
    [InlineData("1", "A", false, false)]
    [InlineData("1 1", "A", true, true)]
    [InlineData("1 2", "A", false, true)]
    [InlineData("1 2", "B", true, false)]
    public void WhenAWallboxIsFirstOrLast_ThenItCannotMoveFurther(string numbers, string name, bool canMoveUp, bool canMoveDown)
    {
        // Arrange
        var loads = Create(numbers);

        // Act & Assert
        Assert.Equal(canMoveUp, LoadRanking.CanMoveUp(loads, Find(loads, name)));
        Assert.Equal(canMoveDown, LoadRanking.CanMoveDown(loads, Find(loads, name)));
    }

    [Fact]
    public void WhenWallboxesAreGrouped_ThenTheLowestNumberComesFirst()
    {
        // Act
        var groups = LoadRanking.GetGroups(Create("7 1 7"));

        // Assert
        Assert.Equal(["B", "AC"], groups.Select(group => string.Concat(group.Select(load => load.Name))));
    }

    private static ChargerLoadDraft[] Create(string numbers) =>
        [.. numbers.Split(' ').Select((number, index) => new ChargerLoadDraft($"{(char)('A' + index)}") { Priority = int.Parse(number) })];

    private static ChargerLoadDraft Find(ChargerLoadDraft[] loads, string name) => loads.Single(load => load.Name == name);

    private static string Describe(ChargerLoadDraft[] loads) => string.Join(' ', loads.Select(load => load.Priority));
}
