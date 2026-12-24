using HomeBlaze.Energy.Blazor.Editing.Fields;
using HomeBlaze.Energy.Blazor.Editing.Fields.Numbers;
using HomeBlaze.Energy.Blazor.Editing.Prices;
using HomeBlaze.Energy.Blazor.Tests.Testing;

namespace HomeBlaze.Energy.Blazor.Tests.Editing.Fields.Numbers;

public class NumberHintTests
{
    [Theory]
    [InlineData("kW", "100", null)]
    [InlineData("kW", "5000", "5000 kW is very much. If it is in watts, enter 5.")]
    [InlineData("kWh", "500", null)]
    [InlineData("kWh", "10000", "10000 kWh is very much. If it is in watt hours, enter 10.")]
    [InlineData("%", "0", null)]
    [InlineData("%", "1", null)]
    [InlineData("%", "0.4", "0.4 % is very little. If it is a share of 1, enter 40.")]
    [InlineData("A", "5000", null)]
    [InlineData(null, "5000", null)]
    public void WhenANumberIsHardlyMeant_ThenTheHintSaysWhatToEnter(string? unit, string number, string? expected)
    {
        // Arrange
        using var culture = new CultureScope();

        // Act
        var hint = NumberHint.Get(unit, decimal.Parse(number, System.Globalization.CultureInfo.InvariantCulture));

        // Assert
        Assert.Equal(expected, hint);
    }

    [Theory]
    [InlineData("USD", "2", null)]
    [InlineData("USD", "30", "30 $ per kWh is very much. If it is in cents, enter 0.3.")]
    [InlineData("USD", "-8", "-8 $ per kWh is very much. If it is in cents, enter -0.08.")]
    [InlineData("GBP", "24.5", "24.5 GBP per kWh is very much. If it is in pence, enter 0.245.")]
    [InlineData(null, "30", "30 per kWh is very much. If it is in cents, enter 0.3.")]
    [InlineData("JPY", "30", null)]
    public void WhenAPriceIsHardlyMeant_ThenTheHintSaysSoInCurrenciesWithCents(string? currency, string price, string? expected)
    {
        // Arrange
        using var culture = new CultureScope();

        // Act
        var hint = NumberHint.GetForPrice(currency, PriceText.GetUnit(currency), decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture));

        // Assert
        Assert.Equal(expected, hint);
    }
}
