using Xunit;
using HomeBlaze.Components.Abstractions.TimeZones;

namespace HomeBlaze.Components.Tests.TimeZones;

public class TimeZoneResolverTests
{
    [Fact]
    public void WhenIdIsValidIana_ThenResolvesThatZone()
    {
        // Arrange
        var januaryNoon = new DateTime(2026, 1, 15, 12, 0, 0, DateTimeKind.Unspecified);

        // Act
        var zone = TimeZoneResolver.Resolve("Europe/Zurich");

        // Assert
        Assert.Equal(TimeSpan.FromHours(1), zone.GetUtcOffset(januaryNoon));
    }

    // Only a host without the old names proves this, such as Ubuntu without the package tzdata-legacy, on which CI runs.
    [Theory]
    [InlineData("Africa/Asmera", "Africa/Asmara")]
    [InlineData("America/Buenos_Aires", "America/Argentina/Buenos_Aires")]
    [InlineData("America/Catamarca", "America/Argentina/Catamarca")]
    [InlineData("America/Cordoba", "America/Argentina/Cordoba")]
    [InlineData("America/Godthab", "America/Nuuk")]
    [InlineData("America/Indianapolis", "America/Indiana/Indianapolis")]
    [InlineData("America/Jujuy", "America/Argentina/Jujuy")]
    [InlineData("America/Louisville", "America/Kentucky/Louisville")]
    [InlineData("America/Mendoza", "America/Argentina/Mendoza")]
    [InlineData("Asia/Calcutta", "Asia/Kolkata")]
    [InlineData("Asia/Katmandu", "Asia/Kathmandu")]
    [InlineData("Asia/Rangoon", "Asia/Yangon")]
    [InlineData("Asia/Saigon", "Asia/Ho_Chi_Minh")]
    [InlineData("Atlantic/Faeroe", "Atlantic/Faroe")]
    [InlineData("Europe/Kiev", "Europe/Kyiv")]
    [InlineData("Pacific/Enderbury", "Pacific/Kanton")]
    [InlineData("Pacific/Ponape", "Pacific/Pohnpei")]
    [InlineData("Pacific/Truk", "Pacific/Chuuk")]
    public void WhenBrowserReportsAnOldName_ThenResolvesTheSameZoneAsItsCurrentName(string oldId, string currentId)
    {
        // Act
        var zone = TimeZoneResolver.Resolve(oldId);

        // Assert
        Assert.NotEqual(TimeZoneInfo.Utc, zone);
        Assert.True(zone.HasSameRules(TimeZoneInfo.FindSystemTimeZoneById(currentId)));
    }

    [Fact]
    public void WhenIdIsUnknown_ThenFallsBackToUtc()
    {
        // Act
        var zone = TimeZoneResolver.Resolve("Totally/Invalid");

        // Assert
        Assert.Equal(TimeZoneInfo.Utc, zone);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void WhenIdIsMissing_ThenFallsBackToUtc(string? id)
    {
        // Act
        var zone = TimeZoneResolver.Resolve(id);

        // Assert
        Assert.Equal(TimeZoneInfo.Utc, zone);
    }
}
