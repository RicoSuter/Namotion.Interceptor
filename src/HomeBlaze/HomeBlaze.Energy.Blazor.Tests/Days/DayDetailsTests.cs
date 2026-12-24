using Bunit;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Results;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Energy.Blazor.Tests.Days;

public class DayDetailsTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(TestResults.Now.UtcDateTime);

    [Fact]
    public async Task WhenADayIsShown_ThenItsChartsHaveANameForAScreenReader()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(CreateResults());

        // Act
        var names = host.RenderPage("day").FindAll("[data-testid=energy-chart] [role=img]").Select(chart => chart.GetAttribute("aria-label")).ToArray();

        // Assert
        Assert.Equal(3, names.Length);
        Assert.StartsWith("Charger left: really between about 08:00 and 09:00", names[1], StringComparison.Ordinal);
    }

    private static SimulationComparison CreateResults() => TestResults.Create() with
    {
        DayProfiles = [TestResults.Profile(Today.AddDays(-1)), TestResults.Profile(Today, intervals: 14 * 12)]
    };

    [Fact]
    public async Task WhenMidnightPassesWithoutNewResults_ThenTheLastDayIsYesterday()
    {
        // Arrange: it is 14:03.
        await using var host = new EnergyPageTestHost(TestResults.Create() with { DayProfiles = [TestResults.Profile(new DateOnly(2026, 5, 20))] });
        var page = host.RenderPage("day");
        var before = page.Find("[data-testid=energy-day] option").Text();

        // Act
        host.Time.Advance(TimeSpan.FromHours(10));

        // Assert
        Assert.Equal("Today, Wed 20 May", before);
        await page.WaitForAssertionAsync(() => Assert.Equal("Yesterday, Wed 20 May", page.Find("[data-testid=energy-day] option").Text()), TestTimeouts.Default);
    }
}
