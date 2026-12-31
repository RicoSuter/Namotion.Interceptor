using HomeBlaze.Services.Display;

namespace HomeBlaze.Services.Tests;

public class DurationFormatterTests
{
    [Theory]
    [InlineData(10, 10d, "s")]
    [InlineData(30, 30d, "s")]
    [InlineData(120, 2d, "m")]
    [InlineData(5 * 60, 5d, "m")]
    [InlineData(60 * 60, 1d, "h")]
    [InlineData(90 * 60, 1.5, "h")]
    [InlineData(24 * 60 * 60, 1d, "d")]
    [InlineData(36 * 60 * 60, 1.5, "d")]
    [InlineData(7 * 24 * 60 * 60, 7d, "d")]
    public void WhenADurationIsFormatted_ThenItIsInItsLargestUnitUpToDays(int totalSeconds, double number, string unit)
    {
        // Act
        var label = DurationFormatter.Format(TimeSpan.FromSeconds(totalSeconds));

        // Assert
        Assert.Equal(number.ToString("0.#") + unit, label);
    }
}
