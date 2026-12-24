using Bunit;
using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Blazor.Tests.Testing;

namespace HomeBlaze.Energy.Blazor.Tests;

public class EnergyManagerWidgetTests
{
    [Fact]
    public async Task WhenThereAreResults_ThenTheWidgetShowsTheSavingTheLabelAndTheChargers()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());
        host.Decide(LoadReasonKind.OnSurplus, 5520m);

        // Act
        var widget = host.RenderWidget();

        // Assert
        Assert.Equal("$12.00", widget.Text("energy-widget-saving"));
        Assert.Contains("in 14 days, about $0.86 per day", widget.Find("[data-testid=energy-widget]").Text(), StringComparison.Ordinal);
        Assert.Equal("Simulation, nothing is controlled", widget.Text("energy-control-label"));
        Assert.Equal("Charger left Really No car With the energy manager Would charge at 5.5 kW There is enough spare solar power.", widget.Text("energy-decision"));
    }

    [Fact]
    public async Task WhenTheManagerHasItsOwnCurrency_ThenTheAmountsHaveIt()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());
        host.Manager.Tariff.Currency = "EUR";

        // Act
        var widget = host.RenderWidget();

        // Assert
        Assert.Equal("EUR 12.00", widget.Text("energy-widget-saving"));
        Assert.Contains("about EUR 0.86 per day", widget.Text("energy-widget"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheManagerCostsMore_ThenTheWidgetDoesNotCallItASaving()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create(costWith: 64m, batteryChangeWith: 0m));

        // Act
        var widget = host.RenderWidget();

        // Assert
        Assert.StartsWith(
            "Energy Simulation, nothing is controlled Would have cost more $14.00 in 14 days, about $1.00 per day",
            widget.Text("energy-widget"),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenThereIsAProblem_ThenTheWidgetNamesIt()
    {
        // Arrange
        await using var host = new EnergyPageTestHost();
        host.Manager.Status = ServiceStatus.Error;
        host.Manager.StatusMessage = "Tariff: ImportPrice is missing.";
        host.Manager.Tariff.ImportPrice = null;

        // Act
        var widget = host.RenderWidget();

        // Assert
        Assert.Equal("\"What you pay\" is still needed in the settings. Open \"Your prices\" in the settings Details Tariff: ImportPrice is missing.", widget.Text("energy-error"));
        Assert.Empty(widget.FindAllById("energy-widget-saving"));
    }
}
