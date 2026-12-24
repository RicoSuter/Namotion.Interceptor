using HomeBlaze.Energy.Blazor.Editing.Fields;
using HomeBlaze.Energy.Blazor.Editing.Fields.Numbers;
using HomeBlaze.Energy.Blazor.Tests.Testing;

namespace HomeBlaze.Energy.Blazor.Tests.Editing.Fields.Numbers;

public class NumberTextTests
{
    [Theory]
    [InlineData("0.30", "0.30")]
    [InlineData("0,30", "0.30")]
    [InlineData(" 5 ", "5")]
    [InlineData("-0,08", "-0.08")]
    [InlineData(".5", "0.5")]
    public void WhenANumberIsTyped_ThenAPointAndACommaSeparateTheDecimals(string text, string expected)
    {
        // Arrange: both languages write one of them between thousands.
        foreach (var name in new[] { "en-US", "de-DE" })
        {
            using var culture = new CultureScope(name);

            // Act
            var isNumber = NumberText.TryParse(text, out var number);

            // Assert
            Assert.True(isNumber);
            Assert.Equal(expected, number.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("five")]
    [InlineData("1.000,5")]
    [InlineData("5 kW")]
    [InlineData("1e3")]
    [InlineData("99999999999999999999999999999")]
    public void WhenTheTextIsNoClearNumber_ThenItIsRejected(string text)
    {
        // Act & Assert
        Assert.False(NumberText.TryParse(text, out _));
    }

    [Fact]
    public void WhenAValueIsTooLargeForTheUnitOfItsField_ThenItIsShownAsItIs()
    {
        // Arrange
        using var culture = new CultureScope();

        // Act
        var text = NumberText.Format(decimal.MaxValue, factor: 0.01m);

        // Assert
        Assert.Equal("79228162514264337593543950335", text);
    }

    [Theory]
    [InlineData("5000", "1000", "5")]
    [InlineData("4600.5", "1000", "4.6005")]
    [InlineData("0.4", "0.01", "40")]
    [InlineData("0.885", "0.01", "88.5")]
    [InlineData("0.30", "1", "0.30")]
    public void WhenAValueIsShownAndTypedAgain_ThenItStaysAsItWasWritten(string value, string factor, string shown)
    {
        // Arrange
        using var culture = new CultureScope();
        var invariant = System.Globalization.CultureInfo.InvariantCulture;

        // Act
        var text = NumberText.Format(decimal.Parse(value, invariant), decimal.Parse(factor, invariant));
        NumberText.TryParse(text, out var number);
        var typed = NumberText.ToValue(number, decimal.Parse(factor, invariant));

        // Assert
        Assert.Equal((shown, value), (text, typed.ToString(invariant)));
    }
}
