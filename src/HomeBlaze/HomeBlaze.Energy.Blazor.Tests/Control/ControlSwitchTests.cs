using Bunit;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;

namespace HomeBlaze.Energy.Blazor.Tests.Control;

/// <summary>Switching the control on and off on the page.</summary>
public class ControlSwitchTests
{
    [Fact]
    public async Task WhenTheOwnerConfirms_ThenTheControlIsSwitchedOnAndSaved()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());
        var dialogs = host.RenderDialogs();
        var page = host.RenderPage();

        // Act
        var click = page.Find("[data-testid=energy-control-start]").ClickAsync();
        var isOnBefore = host.Manager.IsEnabled;
        await dialogs.Find("[data-testid=energy-control-confirm]").ClickAsync();
        await click;

        // Assert
        Assert.False(isOnBefore);
        Assert.Equal((EnergyManagerMode.Active, true, 1), (host.Manager.Mode, host.Manager.IsEnabled, host.Storage.SaveCount));
        Assert.Empty(host.Messages);
        Assert.Equal("Back to simulation", page.Text("energy-control-stop"));
        Assert.Empty(page.FindAllById("energy-control-start"));
    }

    [Fact]
    public async Task WhenTheOwnerCancels_ThenNothingChanges()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());
        var dialogs = host.RenderDialogs();
        var page = host.RenderPage();

        // Act
        var click = page.Find("[data-testid=energy-control-start]").ClickAsync();
        await dialogs.Find("[data-testid=energy-control-cancel]").ClickAsync();
        await click;

        // Assert
        Assert.Equal((EnergyManagerMode.Simulation, false, 0), (host.Manager.Mode, host.Manager.IsEnabled, host.Storage.SaveCount));
        Assert.Single(page.FindAllById("energy-control-start"));
    }

    [Fact]
    public async Task WhenTheOwnerGoesBack_ThenOneClickIsEnoughAndTheManagerRemembersThatItHasControlled()
    {
        // Arrange: the mode stays, so that a wallbox that never charges stays off and the warning about an unprotected cable is shown.
        await using var host = new EnergyPageTestHost(TestResults.Create());
        (host.Manager.Mode, host.Manager.IsEnabled, host.Manager.Control) = (EnergyManagerMode.Active, true, ControlState.Active);
        var page = host.RenderPage();

        // Act
        await page.Find("[data-testid=energy-control-stop]").ClickAsync();

        // Assert
        Assert.Equal((EnergyManagerMode.Active, false, 1), (host.Manager.Mode, host.Manager.IsEnabled, host.Storage.SaveCount));
        Assert.Equal(0, host.OpenedDialogCount);
    }

    [Theory]
    [InlineData(true, true, "This could not be saved, so after a restart of HomeBlaze the energy manager controls nothing.")]
    [InlineData(true, false, "This could not be saved, so after a restart of HomeBlaze the energy manager controls nothing.")]
    [InlineData(false, false, "This could not be saved, so after a restart of HomeBlaze the energy manager controls your wallboxes again.")]
    public async Task WhenTheSwitchCannotBeSaved_ThenItHoldsAndTheOwnerKnowsWhatARestartDoes(bool isStart, bool hasError, string expected)
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());
        host.Storage.IsSavingFailing = !hasError;
        (host.Manager.Mode, host.Manager.IsEnabled) = isStart ? (EnergyManagerMode.Simulation, false) : (EnergyManagerMode.Active, true);
        var dialogs = host.RenderDialogs();
        var page = host.RenderPage();

        // Act
        if (isStart)
        {
            var click = page.Find("[data-testid=energy-control-start]").ClickAsync();
            await dialogs.Find("[data-testid=energy-control-confirm]").ClickAsync();
            await click;
        }
        else
        {
            await page.Find("[data-testid=energy-control-stop]").ClickAsync();
        }

        // Assert
        Assert.Equal(isStart, host.Manager.IsEnabled);
        Assert.Equal(expected, Assert.Single(host.Messages));
    }

    [Fact]
    public async Task WhenTheSettingsHaveAMistake_ThenTheControlCannotBeSwitchedOnButStillOff()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());
        (host.Manager.Status, host.Manager.StatusMessage) = (HomeBlaze.Abstractions.ServiceStatus.Error, "Tariff: ImportPrice is missing.");

        // Act
        var off = host.RenderPage();
        var startCount = off.FindAllById("energy-control-start").Count;
        (host.Manager.Mode, host.Manager.IsEnabled) = (EnergyManagerMode.Active, true);

        // Assert
        Assert.Equal((0, 1), (startCount, host.RenderPage().FindAllById("energy-control-stop").Count));
    }
}
