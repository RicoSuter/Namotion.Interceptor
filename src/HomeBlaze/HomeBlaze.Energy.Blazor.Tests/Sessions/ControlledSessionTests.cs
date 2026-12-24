using Bunit;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Results.RealManager;
using HomeBlaze.Energy.Simulation.House;

namespace HomeBlaze.Energy.Blazor.Tests.Sessions;

/// <summary>Charges that the energy manager really controlled.</summary>
public class ControlledSessionTests
{
    [Fact]
    public async Task WhenTheManagerControlledSomeCharges_ThenEveryOneSaysWhichSideIsReal()
    {
        // Arrange: the newest one was controlled, and the oldest one not at all.
        await using var host = CreateHost(TestResults.Session(daysAgo: 3), Control(TestResults.Session()));

        // Act
        var page = host.RenderPage("charging");

        // Assert
        Assert.Equal("What changes for my cars?", page.FindAll("h2")[0].Text());
        Assert.Equal(
            ["Charge Sun Battery Grid", "Without the energy manager", "With the energy manager", "Saved", "Day"],
            page.FindAll("[data-testid=energy-sessions] thead th").Select(header => header.Text()));
        Assert.Equal(["Simulated", "Real"], GetMarks(page, "energy-session-real"));
        Assert.Equal(["Real", "Simulated"], GetMarks(page, "energy-session-managed"));
        Assert.Equal("Without it: Simulated: 10 kWh, 08:15 to 09:15 $2.40 sun 2 kWh, battery 1 kWh, grid 7 kWh", page.FindAllById("energy-session-real")[0].Text());
        Assert.Equal("With it: Real: 10 kWh, 11:15 to 13:15 $0.50 sun 10 kWh", page.FindAllById("energy-session-managed")[0].Text());
        Assert.Equal("Saved $1.90", page.FindAllById("energy-session-saved")[0].Text());
    }

    [Theory]
    [InlineData(0.01, "Real", "Simulated")]
    [InlineData(0.5, "Real", "Simulated")]
    [InlineData(0.51, "Simulated", "Real")]
    [InlineData(0.99, "Simulated", "Real")]
    public async Task WhenTheManagerWasSwitchedDuringACharge_ThenTheLargerPartOfItsTimeDecidesWhichSideIsReal(double activeShare, string without, string with)
    {
        // Arrange
        await using var host = CreateHost(Control(TestResults.Session()) with { ActiveShare = (decimal)activeShare });

        // Act
        var page = host.RenderPage("charging");

        // Assert
        Assert.Equal(without, Assert.Single(GetMarks(page, "energy-session-real")));
        Assert.Equal(with, Assert.Single(GetMarks(page, "energy-session-managed")));
        Assert.Contains("10 kWh, 11:15 to 13:15", page.FindAllById(with == "Real" ? "energy-session-managed" : "energy-session-real")[0].Text(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenAChargeCountsAsRealButMostOfTheTimeWasSimulated_ThenTheSavingInTotalIsNotCalledReal()
    {
        // Arrange: the energy manager was only active on the last day.
        await using var host = CreateHost(Control(TestResults.Session()) with { ActiveShare = 0.6m });

        // Act
        var page = host.RenderPage("overview");

        // Assert
        Assert.Contains("you would have saved", page.Text("energy-section-savings"), StringComparison.Ordinal);
        Assert.Contains("the rest is simulated", page.Text("energy-section-savings"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheManagerControlledEveryCharge_ThenNoCarWouldHaveLeftWithLess()
    {
        // Arrange: it got what it really got, so there is nothing to compare.
        await using var host = CreateHost(Control(TestResults.Session()));

        // Act & Assert
        Assert.Empty(host.RenderPage("charging").FindAllById("energy-less"));
    }

    [Fact]
    public async Task WhenTheCarReallyLeftBelowItsMinimum_ThenThisIsNotOnlySimulated()
    {
        // Arrange
        var session = Control(TestResults.Session());
        session = session with
        {
            Real = session.Real with { Level = 0.3m }, WithManager = session.WithManager with { Level = 0.3m },
            Vehicle = new SessionVehicle("Small car", 0.1m, 0.4m)
        };
        await using var host = CreateHost(session);

        // Act & Assert
        Assert.Equal("It left below the 40% that it should always have", host.RenderPage("charging").Text("energy-session-below"));
    }

    [Fact]
    public async Task WhenAnotherManagerControlledTheCharge_ThenTheRealSideSaysSo()
    {
        // Arrange
        await using var host = CreateHost(TestResults.Session() with { OtherActiveShare = 1m });

        // Act & Assert
        Assert.Equal("Another energy manager controlled it", host.RenderPage("charging").Text("energy-session-other"));
    }

    private static EnergyPageTestHost CreateHost(params SessionResult[] sessions)
    {
        var results = TestResults.Create();
        return new EnergyPageTestHost(results with
        {
            Sessions = [.. sessions],
            ActivePeriods = sessions.Any(session => session.ActiveShare > 0m) ? [new ActivePeriod(results.To.AddDays(-1), results.To)] : []
        });
    }

    // Really from 11:15 to 13:15.
    private static SessionResult Control(SessionResult session) => session with
    {
        ActiveShare = 1m,
        Real = session.Real with
        {
            StartedAt = session.PluggedInAt.AddHours(3), EndedAt = session.PluggedInAt.AddHours(5), Energy = new EnergySplit(10_000m, 0m, 0m), Cost = new EnergyCost(0.5m, 0m, 0m)
        }
    };

    private static string[] GetMarks(IRenderedComponent<EnergyManagerPage> page, string testId) =>
        [.. page.FindAllById(testId).Select(cell => cell.QuerySelector(".energy-session-mark")!.Text().TrimEnd(':'))];
}
