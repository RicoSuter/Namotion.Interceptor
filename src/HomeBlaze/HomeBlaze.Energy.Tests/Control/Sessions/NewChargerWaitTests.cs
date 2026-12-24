using HomeBlaze.Energy.Control.Sessions;

namespace HomeBlaze.Energy.Tests.Control.Sessions;

public class NewChargerWaitTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void WhenNothingWaits_ThenItStaysLikeThis()
    {
        // Arrange
        var wait = new NewChargerWait();

        // Act & Assert
        Assert.Null(Follow(wait, 0, 20));
        Assert.Null(Follow(wait, 100, 110));
    }

    [Fact]
    public void WhenAChargerIsNew_ThenItWaitsForFifteenMinutes()
    {
        // Arrange
        var wait = new NewChargerWait();

        // Act
        wait.Begin(Start);

        // Assert
        Assert.Equal(Start.AddMinutes(15), Follow(wait, 0, 14));
        Assert.Null(Follow(wait, 15, 15));
        Assert.Null(wait.Since);
    }

    [Theory]
    [InlineData(10, false, 15)]
    [InlineData(11, false, 26)]
    [InlineData(600, false, 615)]
    [InlineData(9, true, 24)]
    public void WhenAnotherChargerCanHaveBeenThereMeanwhile_ThenTheWaitBeginsAgain(int minute, bool isInterrupted, int expectedMinute)
    {
        // Arrange: followed until 8 min.
        var wait = new NewChargerWait(Start, followedAt: Start.AddMinutes(8), isInterrupted);

        // Act: it only counts once the charger has answered.
        wait.Follow(hasAnswered: false, Start.AddMinutes(minute));
        wait.Follow(hasAnswered: true, Start.AddMinutes(minute));

        // Assert
        Assert.Equal(Start.AddMinutes(expectedMinute), wait.Until);
    }

    [Fact]
    public void WhenTheHostRestartsAgainBeforeTheChargerHasAnswered_ThenTheWaitStillBeginsAgain()
    {
        // Arrange: the first start is long after the last one.
        var first = new NewChargerWait(Start, followedAt: Start.AddMinutes(5));
        first.Follow(hasAnswered: false, Start.AddHours(1));

        // Act
        var second = new NewChargerWait(first.Since, first.FollowedAt);
        second.Follow(hasAnswered: true, Start.AddHours(1).AddMinutes(1));

        // Assert
        Assert.Equal(Start.AddHours(1).AddMinutes(15), second.Until);
    }

    [Fact]
    public void WhenTheClockIsSetBack_ThenItDoesNotWaitLonger()
    {
        // Arrange
        var wait = new NewChargerWait(Start, followedAt: Start);

        // Act
        wait.Follow(hasAnswered: true, Start.AddHours(-5));

        // Assert
        Assert.Equal(Start.AddHours(-5).AddMinutes(15), wait.Until);
    }

    private static DateTimeOffset? Follow(NewChargerWait wait, int fromMinute, int toMinute)
    {
        for (var time = Start.AddMinutes(fromMinute); time <= Start.AddMinutes(toMinute); time = time.AddSeconds(30))
        {
            wait.Follow(hasAnswered: true, time);
        }

        return wait.Until;
    }
}
