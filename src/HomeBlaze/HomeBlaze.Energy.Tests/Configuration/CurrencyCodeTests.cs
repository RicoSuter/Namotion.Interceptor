using HomeBlaze.Energy.Configuration;

namespace HomeBlaze.Energy.Tests.Configuration;

public class CurrencyCodeTests
{
    [Theory]
    [InlineData("CHF", true)]
    [InlineData("eur", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("€", false)]
    [InlineData("US$", false)]
    [InlineData("CHF ", false)]
    [InlineData("ÄÖÜ", false)]
    [InlineData("EURO", false)]
    public void WhenATextHasThreeLetters_ThenItIsACode(string? text, bool expected)
    {
        // Act & Assert
        Assert.Equal(expected, CurrencyCode.IsValid(text));
    }
}
