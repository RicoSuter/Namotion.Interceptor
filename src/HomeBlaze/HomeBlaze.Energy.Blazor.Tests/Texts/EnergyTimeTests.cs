using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Blazor.Texts;

namespace HomeBlaze.Energy.Blazor.Tests.Texts;

public class EnergyTimeTests
{
    [Fact]
    public void WhenTheServerHasAnotherLanguage_ThenDaysAndMonthsAreEnglish()
    {
        // Arrange
        using var culture = new CultureScope("de-CH");

        // Act & Assert
        Assert.Equal("Tue 19 May", EnergyTime.FormatDay(new DateOnly(2026, 5, 19)));
    }

    [Theory]
    [InlineData("2026-10-25T00:50:00Z", "02:50 summer time")]
    [InlineData("2026-10-25T01:10:00Z", "02:10 winter time")]
    [InlineData("2026-10-24T23:59:00Z", "01:59")]
    [InlineData("2026-10-25T02:00:00Z", "03:00")]
    [InlineData("2026-03-29T01:00:00Z", "03:00")]
    public void WhenAnHourOccursTwice_ThenTheTimeSaysWhichOne(string time, string expected)
    {
        // Arrange
        var timeZone = new TimeZoneDisplayService();
        timeZone.SetResolved(TimeZonePreference.Automatic, TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich"));

        // Act
        var text = EnergyTime.FormatTime(timeZone, DateTimeOffset.Parse(time, System.Globalization.CultureInfo.InvariantCulture));

        // Assert
        Assert.Equal(expected, text);
    }
}
