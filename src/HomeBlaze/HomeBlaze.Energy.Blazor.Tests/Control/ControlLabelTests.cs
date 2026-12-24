using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Blazor.Tests.Control;

/// <summary>Whether something is controlled, and by whom, at one glance.</summary>
public class ControlLabelTests
{
    [Theory]
    [InlineData(false, ControlState.Off, "Simulation, nothing is controlled")]
    [InlineData(false, ControlState.GivingBack, "Gives your wallbox back")]
    [InlineData(true, ControlState.Off, "Starts to control")]
    [InlineData(true, ControlState.Starting, "Starts to control")]
    [InlineData(true, ControlState.Active, "Controls your wallbox")]
    [InlineData(true, ControlState.DataMissing, "On, but the spare solar power is not known")]
    [InlineData(true, ControlState.Error, "On, but cannot control")]
    public async Task WhenTheControlHasAState_ThenPageAndWidgetNameIt(bool isOn, ControlState state, string expected)
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());
        (host.Manager.Mode, host.Manager.IsEnabled, host.Manager.Control) = (EnergyManagerMode.Active, isOn, state);

        // Act & Assert
        Assert.Equal((expected, expected), (host.RenderPage().Text("energy-control-label"), host.RenderWidget().Text("energy-control-label")));
    }

    [Fact]
    public async Task WhenAWallboxStaysOffWithoutControl_ThenTheLabelDoesNotSayThatNothingIsControlled()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());
        (host.Load.Mode, host.Load.Control, host.Charger.IsPaused) = (FlexibleLoadMode.Off, LoadControlState.KeptOff, true);

        // Act & Assert
        Assert.Equal("Simulation, but Charger left stays paused", host.RenderPage().Text("energy-control-label"));
    }

    [Fact]
    public async Task WhenAnotherEnergyManagerControlsTheWallbox_ThenTheLabelNamesIt()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());
        var other = host.AddManager("Garage", TestResults.Create());
        (other.Mode, other.IsEnabled, other.Control) = (EnergyManagerMode.Active, true, ControlState.Active);

        // Act & Assert
        Assert.Equal("Simulation, \"Garage\" controls your wallbox", host.RenderPage().Text("energy-control-label"));
    }

    [Fact]
    public async Task WhenTheEnergyManagerIsNotRunning_ThenItDoesNotClaimToControl()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());
        (host.Manager.Mode, host.Manager.IsEnabled, host.Manager.Status) = (EnergyManagerMode.Active, true, ServiceStatus.Stopped);

        // Act & Assert
        Assert.Equal("Not running, nothing is controlled", host.RenderPage().Text("energy-control-label"));
    }
}
