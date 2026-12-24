using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Blazor.Texts;

namespace HomeBlaze.Energy.Blazor.Tests.Texts;

public class CurrencyTextTests
{
    [Theory]
    [InlineData("de-CH", "CHF", "CHF")]
    [InlineData("de-DE", "EUR", "€")]
    [InlineData("en-US", "USD", "$")]
    [InlineData("", null, null)]
    [InlineData("de", null, null)]
    [InlineData("en-001", null, null)]
    public void WhenNoCurrencyIsSet_ThenItIsTheOneOfTheComputerIfItHasOne(string culture, string? expected, string? expectedSign)
    {
        // Arrange
        using var scope = new CultureScope(culture);

        // Act
        var (empty, blank) = (CurrencyText.Get((string?)null), CurrencyText.Get(" "));

        // Assert: a language without a country does not say the currency.
        Assert.Equal((expected, expected, expected), (CurrencyText.Detected, empty, blank));
        Assert.Equal(expectedSign, CurrencyText.GetSign(empty));
    }

    [Theory]
    [InlineData("de-CH", "EUR", "EUR", "EUR")]
    [InlineData("de-DE", "eur", "EUR", "€")]
    [InlineData("", "CHF", "CHF", "CHF")]
    [InlineData("en-US", "Franken", null, null)]
    public void WhenACurrencyIsSet_ThenTheOneOfTheComputerDoesNotMatter(string culture, string setting, string? expected, string? expectedSign)
    {
        // Arrange
        using var scope = new CultureScope(culture);

        // Act
        var currency = CurrencyText.Get(setting);

        // Assert
        Assert.Equal((expected, expectedSign), (currency, CurrencyText.GetSign(currency)));
    }
}
