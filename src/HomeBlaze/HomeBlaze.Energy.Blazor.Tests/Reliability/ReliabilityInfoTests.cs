using Bunit;
using HomeBlaze.Energy.Blazor.Tests.Testing;

namespace HomeBlaze.Energy.Blazor.Tests.Reliability;

public class ReliabilityInfoTests
{
    [Fact]
    public async Task WhenTheSimulationIsCloseToTheMeters_ThenThePageSaysSoAndShowsBoth()
    {
        // Arrange: 15 days with 10 kWh each really.
        await using var host = new EnergyPageTestHost(TestResults.Create());

        // Act
        var page = host.RenderPage("check");

        // Assert
        Assert.StartsWith("The simulation matches your meters well", page.Text("energy-verdict"), StringComparison.Ordinal);
        Assert.Contains("Bought from the grid 150 kWh 156 kWh", page.Text("energy-section-reliability"), StringComparison.Ordinal);
        Assert.Equal("100% of the time since Wed 6 May was recorded completely. Only this time counts.", page.Text("energy-covered"));
        Assert.Empty(page.FindAllById("energy-hint"));
    }

    [Fact]
    public async Task WhenTheMetersDoNotAddUp_ThenThePageSaysWhatToCheck()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create() with { NegativeConsumption = 0.15m });

        // Act
        var page = host.RenderPage("check");

        // Assert
        Assert.Contains("Check whether a meter is missing", page.Text("energy-hint"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(0.5, false)]
    public async Task WhenTheSimulationIsFarAway_ThenItIsOnlyCalledNormalWhileTheMetersAddUp(double negativeConsumption, bool isNormal)
    {
        // Arrange
        var results = TestResults.Create() with { NegativeConsumption = (decimal)negativeConsumption };
        await using var host = new EnergyPageTestHost(results with
        {
            Days = [results.Days[0] with { WithoutManager = TestResults.Totals(9m, 40_000m) }]
        });

        // Act
        var verdict = host.RenderPage("check").Text("energy-verdict");

        // Assert
        Assert.StartsWith("The simulation is far from your meters", verdict, StringComparison.Ordinal);
        Assert.Equal(isNormal, verdict.Contains("This is normal", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(1, 0, "Check the meters and the battery in the settings.")]
    [InlineData(1, 1, "This is normal for days on which no energy manager controlled your cars and they did not charge at once, for example with a timer. Otherwise check the meters and the battery in the settings.")]
    [InlineData(0, 2, "This is normal when your cars do not charge at once today, for example with a timer. Otherwise check the meters and the battery in the settings.")]
    public async Task WhenTheManagerReallyControlledTheCars_ThenATimerIsNoExcuseForTheseDays(int controlledDays, int otherDays, string expected)
    {
        // Arrange
        var results = TestResults.Create();
        var day = results.Days[0] with { WithoutManager = TestResults.Totals(9m, 40_000m) };
        await using var host = new EnergyPageTestHost(results with
        {
            Days = [.. Enumerable.Repeat(day with { ActiveShare = 1m }, controlledDays), .. Enumerable.Repeat(day, otherDays)]
        });

        // Act & Assert
        Assert.EndsWith($"that you really bought and sold. {expected}", host.RenderPage("check").Text("energy-verdict"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.15, 1)]
    public async Task WhenThereIsSomethingToCheck_ThenALinkOpensTheHouseInTheSettings(double negativeConsumption, int expected)
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create() with { NegativeConsumption = (decimal)negativeConsumption });

        // Act
        var links = host.RenderPage("check").FindAll("[data-testid=energy-section-reliability] [data-testid=energy-open-settings]");
        foreach (var link in links)
        {
            await link.ClickAsync();
        }

        // Assert
        Assert.Equal((expected, expected), (links.Count, host.OpenedDialogCount));
        Assert.All(links, link => Assert.Equal("Open \"Your house\" in the settings", link.Text()));
    }

    [Fact]
    public async Task WhenNothingCanBeComparedYet_ThenThereAreNoNumbersThatLookLikeMeasuredOnes()
    {
        // Arrange: the only car has been there since the first day.
        var results = TestResults.Create();
        await using var host = new EnergyPageTestHost(results with { Days = [.. results.Days.Select(day => day with { IsPreliminary = true })] });

        // Act
        var page = host.RenderPage("check");

        // Assert
        Assert.StartsWith("Not known yet", page.Text("energy-verdict"), StringComparison.Ordinal);
        Assert.Empty(page.FindAll("[data-testid=energy-section-reliability] table"));
    }
}
