using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Blazor.Texts;

namespace HomeBlaze.Energy.Blazor.Tests.Texts;

public sealed class EnergyFormatTests : IDisposable
{
    private readonly CultureScope _culture = new();

    public void Dispose() => _culture.Dispose();

    [Theory]
    [InlineData(0, "0 W")]
    [InlineData(449.6, "450 W")]
    [InlineData(999.6, "1 kW")]
    [InlineData(5520, "5.5 kW")]
    [InlineData(-2040, "-2 kW")]
    public void WhenPowerIsFormatted_ThenItIsNeverShownInWattsFromOneKilowatt(double power, string expected)
    {
        // Act
        var text = EnergyFormat.Power((decimal)power);

        // Assert
        Assert.Equal(expected, text);
    }

    [Theory]
    [InlineData(0, "0 kWh")]
    [InlineData(-20, "0 kWh")]
    [InlineData(350, "0.4 kWh")]
    [InlineData(16049, "16 kWh")]
    [InlineData(99960, "100 kWh")]
    [InlineData(312400, "312 kWh")]
    public void WhenEnergyIsFormatted_ThenItIsShownInKilowattHoursWithSensiblePrecision(double energy, string expected)
    {
        // Act
        var text = EnergyFormat.Energy((decimal)energy);

        // Assert
        Assert.Equal(expected, text);
    }

    [Theory]
    [InlineData("en-US", "USD", 12.345, "$12.35")]
    [InlineData("en-US", "USD", -0.001, "$0.00")]
    [InlineData("en-US", "CHF", 1234.5, "CHF 1,234.50")]
    [InlineData("en-US", "CHF", -12.3, "-CHF 12.30")]
    [InlineData("de-DE", "EUR", 1234.5, "1.234,50 €")]
    [InlineData("de-DE", "EUR", -12.3, "-12,30 €")]
    [InlineData("de-DE", "USD", -12.3, "-12,30 USD")]
    [InlineData("de-CH", "EUR", 12.3, "EUR 12.30")]
    [InlineData("ja-JP", "JPY", 1234.5, "¥1,235")]
    [InlineData("ja-JP", "USD", 12.3, "USD 12.30")]
    [InlineData("", "CHF", -12.345, "-CHF 12.35")]
    [InlineData("de-DE", "JPY", 3865.56, "3.866 JPY")]
    [InlineData("en-US", "KWD", 1.2345, "KWD 1.235")]
    [InlineData("en-US", "XYZ", 1.2345, "XYZ 1.23")]
    [InlineData("", null, 12.345, "12.35")]
    [InlineData("", null, -3.2, "-3.20")]
    public void WhenMoneyIsFormatted_ThenItHasTheCurrencyInTheNumberFormatOfTheInstallation(string culture, string? currency, double amount, string expected)
    {
        // Arrange
        using var scope = new CultureScope(culture);

        // Act
        var text = EnergyFormat.Money((decimal)amount, currency);

        // Assert
        Assert.Equal(expected, text);
    }

    [Theory]
    [InlineData(0, "less than 1 min")]
    [InlineData(3, "3 min")]
    [InlineData(80, "1 h 20 min")]
    [InlineData(120, "2 h")]
    [InlineData(60 * 24, "1 day")]
    [InlineData(60 * 60, "2 days")]
    public void WhenADurationIsFormatted_ThenItIsShort(int minutes, string expected)
    {
        // Act
        var text = EnergyFormat.Duration(TimeSpan.FromMinutes(minutes));

        // Assert
        Assert.Equal(expected, text);
    }

    [Theory]
    [InlineData(0, "less than 1 hour")]
    [InlineData(0.04, "less than 1 hour")]
    [InlineData(0.05, "1 hour")]
    [InlineData(0.5, "12 hours")]
    [InlineData(1.04, "1 day")]
    [InlineData(3.44, "3.4 days")]
    [InlineData(13.96, "14 days")]
    public void WhenAPeriodIsFormatted_ThenShortOnesAreMoreExact(double days, string expected)
    {
        // Act
        var text = EnergyFormat.Days((decimal)days);

        // Assert
        Assert.Equal(expected, text);
    }

    [Theory]
    [InlineData(0.976, "98%")]
    [InlineData(-0.04, "-4%")]
    [InlineData(-0.001, "0%")]
    public void WhenAShareIsFormatted_ThenItIsAWholePercent(double share, string expected)
    {
        // Act
        var text = EnergyFormat.Percent((decimal)share);

        // Assert
        Assert.Equal(expected, text);
    }

    [Theory]
    [InlineData(4140, 7600, "4.1 to 7.6 kW")]
    [InlineData(800, 1400, "800 W to 1.4 kW")]
    [InlineData(500, 800, "500 to 800 W")]
    [InlineData(11000, 11030, "11 kW")]
    public void WhenAPowerChanges_ThenItsRangeNamesTheUnitOnce(int minimum, int maximum, string expected)
    {
        // Act & Assert
        Assert.Equal(expected, EnergyFormat.PowerRange(minimum, maximum));
    }
}
