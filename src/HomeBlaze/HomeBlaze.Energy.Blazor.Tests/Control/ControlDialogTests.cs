using Bunit;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using MudBlazor;

namespace HomeBlaze.Energy.Blazor.Tests.Control;

/// <summary>What an owner reads before he lets the energy manager control his wallboxes.</summary>
public class ControlDialogTests
{
    [Fact]
    public async Task WhenTheDialogOpens_ThenItNamesTheWallboxesAndWhatHappensToThem()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());

        // Act
        var dialog = Open(host);

        // Assert
        Assert.Equal(["Charger left With the sun"], dialog.FindAllById("energy-control-wallbox").Select(wallbox => wallbox.Text()));
        var text = dialog.Text("energy-control-dialog");
        Assert.Contains("It pauses your cars and changes how fast they charge", text, StringComparison.Ordinal);
        Assert.Contains("It never lets a car charge faster than the limit that is set at the wallbox.", text, StringComparison.Ordinal);
        Assert.Contains("\"Back to simulation\" on the page gives your wallboxes back within some minutes.", text, StringComparison.Ordinal);
        Assert.Contains("a paused car stays paused until HomeBlaze runs again", text, StringComparison.Ordinal);
        Assert.Empty(dialog.FindAllById("energy-control-check"));
    }

    [Fact]
    public async Task WhenAWallboxHasItsOwnLimitOrNeverCharges_ThenTheDialogSaysWhatIsDifferent()
    {
        // Arrange: 16 A on 3 phases.
        await using var host = new EnergyPageTestHost(TestResults.Create());
        (host.Load.MaximumCurrent, host.Load.Mode) = (16m, FlexibleLoadMode.Off);

        // Act
        var text = Open(host).Text("energy-control-dialog");

        // Assert
        Assert.Contains("Charger left Never charge", text, StringComparison.Ordinal);
        Assert.Contains("At Charger left it can be up to 11 kW, as you have set it here, also when less is set at the wallbox.", text, StringComparison.Ordinal);
        Assert.Contains("One that is set to \"Never charge\" stays paused until you change that.", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("unknown", "There are not enough recorded days yet to check whether your meters are right.")]
    [InlineData("poor", "The energy manager does not fit your meters yet, so it can charge at the wrong times. Look at the tab Check first.")]
    public async Task WhenTheCheckIsNotGood_ThenTheDialogSaysSoButAllowsIt(string check, string expected)
    {
        // Arrange
        var results = TestResults.Create();
        await using var host = new EnergyPageTestHost(check == "poor"
            ? results with { NegativeConsumption = 0.5m }
            : results with { Days = [.. results.Days.Select(day => day with { IsPreliminary = true })] });

        // Act
        var dialog = Open(host);

        // Assert
        Assert.Equal(expected, dialog.Text("energy-control-check"));
        Assert.False(dialog.Find("[data-testid=energy-control-confirm]").HasAttribute("disabled"));
    }

    [Fact]
    public async Task WhenNoWallboxTakesCommands_ThenThereIsNothingToConfirm()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());
        host.Add("Charger", new PlainCharger { Title = "Charger left" });

        // Act
        var dialog = Open(host);

        // Assert
        Assert.Equal("Charger left cannot be controlled, because it takes no commands", dialog.Text("energy-control-wallbox"));
        Assert.True(dialog.Find("[data-testid=energy-control-confirm]").HasAttribute("disabled"));
    }

    [Fact]
    public async Task WhenAWallboxIsMissing_ThenTheDialogSaysThatItIsControlledLater()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());
        host.Load.ChargerPath = "/Gone";

        // Act & Assert
        Assert.Equal("Left cannot be found now. It is controlled once it is there", Open(host).Text("energy-control-wallbox"));
    }

    [Fact]
    public async Task WhenAnotherEnergyManagerControlsTheWallbox_ThenOnlyOneOfThemCan()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());
        var other = host.AddManager("Garage", TestResults.Create());
        (other.Mode, other.IsEnabled, other.Control) = (EnergyManagerMode.Active, true, ControlState.Active);

        // Act
        var dialog = Open(host);

        // Assert
        Assert.Equal(
            "\"Garage\" already controls Charger left, and only one energy manager can. Switch that one back to simulation first.", dialog.Text("energy-control-conflict"));
        Assert.True(dialog.Find("[data-testid=energy-control-confirm]").HasAttribute("disabled"));
    }

    private static IRenderedComponent<MudDialogProvider> Open(EnergyPageTestHost host)
    {
        var dialogs = host.RenderDialogs();

        // The click only ends with the dialog.
        _ = host.RenderPage().Find("[data-testid=energy-control-start]").ClickAsync();
        return dialogs;
    }
}
