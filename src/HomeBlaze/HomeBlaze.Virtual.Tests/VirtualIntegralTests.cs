using HomeBlaze.Virtual.Runtime;
using Microsoft.Extensions.Time.Testing;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Virtual.Tests;

public class VirtualIntegralTests
{
    private readonly FakeTimeProvider _timeProvider = new();

    private VirtualIntegral CreateStarted(decimal? value)
    {
        var integral = new VirtualIntegral(_timeProvider);
        integral.Start();
        integral.Advance(value);
        return integral;
    }

    private void Advance(VirtualIntegral integral, double seconds, decimal? nextValue)
    {
        _timeProvider.Advance(TimeSpan.FromSeconds(seconds));
        integral.Advance(nextValue);
    }

    private static void AssertPublishes(decimal expected, VirtualIntegral integral)
    {
        integral.Publish();
        Assert.NotNull(integral.Value);
        Assert.Equal((double)expected, (double)integral.Value.Value, 0.0001);
    }

    [Fact]
    public void WhenTheValueChangesIrregularly_ThenEachValueCountsForAsLongAsItHeld()
    {
        // Arrange
        var integral = CreateStarted(6000);
        integral.Restore(null);

        // Act
        Advance(integral, 7, 3000);
        Advance(integral, 25, 0);
        Advance(integral, 20, 0);

        // Assert
        AssertPublishes(32.5m, integral);
    }

    [Fact]
    public void WhenTheValueIsConstant_ThenRepeatedAdvancesAddItUp()
    {
        // Arrange
        var integral = CreateStarted(3600);
        integral.Restore(null);

        // Act
        for (var index = 0; index < 10; index++)
        {
            Advance(integral, 10, 3600);
        }

        // Assert
        AssertPublishes(100, integral);
    }

    [Fact]
    public void WhenTheValueIsMissing_ThenTheTimeIsNotCounted()
    {
        // Arrange
        var integral = CreateStarted(3600);
        integral.Restore(null);

        // Act
        Advance(integral, 10, null);
        Advance(integral, 10, 3600);
        Advance(integral, 5, 3600);

        // Assert
        AssertPublishes(15, integral);
    }

    [Fact]
    public void WhenTheValueIsNegative_ThenItIsSubtracted()
    {
        // Arrange
        var integral = CreateStarted(3600);
        integral.Restore(null);

        // Act
        Advance(integral, 5, -3600);
        Advance(integral, 20, 0);

        // Assert
        AssertPublishes(-15, integral);
    }

    [Fact]
    public void WhenMoreThan30SecondsPass_ThenTheyAreNotCounted()
    {
        // Arrange
        var integral = CreateStarted(3600);
        integral.Restore(null);

        // Act
        Advance(integral, 31, 3600);
        Advance(integral, 10, 3600);

        // Assert
        AssertPublishes(10, integral);
    }

    [Fact]
    public void WhenItIsNotRestored_ThenNothingIsPublished()
    {
        // Arrange
        var integral = CreateStarted(3600);
        Advance(integral, 10, 3600);

        // Act
        var hasChanged = integral.Publish();

        // Assert
        Assert.False(hasChanged);
        Assert.False(integral.IsRestored);
        Assert.Null(integral.Value);
    }

    [Fact]
    public void WhenItIsRestored_ThenTheTimeBeforeCountsToo()
    {
        // Arrange
        var integral = CreateStarted(3600);
        Advance(integral, 5, 3600);

        // Act
        integral.Restore(1000);

        // Assert
        Assert.True(integral.IsRestored);
        AssertPublishes(1005, integral);
    }

    [Fact]
    public void WhenTheSumIsTheSame_ThenPublishReportsNoChange()
    {
        // Arrange
        var integral = CreateStarted(0);
        integral.Restore(1000);
        var isFirstAChange = integral.Publish();
        Advance(integral, 10, 0);

        // Act
        var isSecondAChange = integral.Publish();

        // Assert
        Assert.True(isFirstAChange);
        Assert.False(isSecondAChange);
    }

    [Fact]
    public void WhenItIsStartedAgain_ThenItForgetsTheSumAndTheTimeInBetween()
    {
        // Arrange
        var integral = CreateStarted(3600);
        integral.Restore(1000);
        integral.Publish();
        _timeProvider.Advance(TimeSpan.FromSeconds(20));

        // Act
        integral.Start();
        integral.Advance(3600);
        var valueAfterStart = integral.Value;
        Advance(integral, 10, 3600);
        integral.Restore(2000);

        // Assert
        Assert.Null(valueAfterStart);
        AssertPublishes(2010, integral);
    }

    [Theory]
    [InlineData("79228162514264337593543950335")]
    [InlineData("-79228162514264337593543950335")]
    public void WhenTheSumIsBeyondADecimal_ThenTheLastValueStays(string value)
    {
        // Arrange
        var huge = decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
        var integral = CreateStarted(huge);
        integral.Restore(double.MaxValue * Math.Sign(huge) / 2);

        // Act
        Advance(integral, 20, huge);
        var hasChanged = integral.Publish();

        // Assert
        Assert.False(hasChanged);
        Assert.Null(integral.Value);
    }

    [Fact]
    public async Task WhenAdvancesRunConcurrently_ThenEveryStretchCountsOnce()
    {
        // Arrange
        var integral = CreateStarted(3600);
        integral.Restore(null);
        using var isDone = new CancellationTokenSource();
        var advances = Enumerable.Range(0, 4)
            .Select(_ => DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
            {
                while (!isDone.IsCancellationRequested)
                {
                    integral.Advance(3600);
                }
            }))
            .ToArray();

        // Act
        for (var index = 0; index < 1000; index++)
        {
            _timeProvider.Advance(TimeSpan.FromMilliseconds(10));
        }

        await isDone.CancelAsync();
        await Task.WhenAll(advances);
        integral.Advance(3600);

        // Assert
        AssertPublishes(10, integral);
    }
}
