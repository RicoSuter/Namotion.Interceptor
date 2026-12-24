using Bunit;
using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Control.Notices;
using HomeBlaze.Energy.Loads;

namespace HomeBlaze.Energy.Blazor.Tests.Control;

/// <summary>What is said at the top of the page when the control does not work as the owner expects.</summary>
public class ControlAlertsTests
{
    [Theory]
    [InlineData(ControlNoticeKind.Information, ControlState.Starting, "It waits. Details Technical.")]
    [InlineData(ControlNoticeKind.Error, ControlState.Error, "It waits. Details Technical.")]
    [InlineData(ControlNoticeKind.InvalidConfiguration, ControlState.Error, "It waits. Open the settings Details Technical.")]
    [InlineData(ControlNoticeKind.SurplusUnknown, ControlState.DataMissing, "It waits. Open \"Your house\" in the settings Details Technical.")]
    [InlineData(ControlNoticeKind.CircuitUnprotected, ControlState.Off, "It waits. Details Technical.")]
    public async Task WhenTheControlHasANotice_ThenPageAndWidgetShowItsSentencesAndWhatHelps(ControlNoticeKind kind, ControlState state, string expected)
    {
        // Arrange
        await using var host = CreateHost(state, new ControlNotice(kind, "It waits.", "Technical."));

        // Act & Assert
        Assert.Equal((expected, expected), (host.RenderPage().Text("energy-control-alert"), host.RenderWidget().Text("energy-control-alert")));
    }

    [Fact]
    public async Task WhenTheSurplusIsMissingForAMoment_ThenNothingIsSaidYet()
    {
        // Arrange: for 3 minutes everything stays as it is.
        await using var host = CreateHost(ControlState.Active, new ControlNotice(ControlNoticeKind.SurplusUnknown, "Grid meter 1 is offline."));

        // Act & Assert
        Assert.Empty(host.RenderPage().FindAllById("energy-control-alert"));
    }

    [Fact]
    public async Task WhenAnotherEnergyManagerControlsTheWallboxes_ThenItProtectsTheCable()
    {
        // Arrange
        await using var host = CreateHost(
            ControlState.Off, new ControlNotice(ControlNoticeKind.CircuitUnprotected, "It is too much."));
        var other = host.AddManager("Other", TestResults.Create());
        (other.Mode, other.IsEnabled, other.Control) = (EnergyManagerMode.Active, true, ControlState.Active);

        // Act & Assert
        Assert.Empty(host.RenderPage().FindAllById("energy-control-alert"));
    }

    [Fact]
    public async Task WhenAWallboxIsGone_ThenTheOwnerCanSayThatHeHasCheckedIt()
    {
        // Arrange
        await using var host = CreateHost(ControlState.Off, new ControlNotice(ControlNoticeKind.Warning, "It is gone.") { DeviceKey = "Key" });

        var dialogs = host.RenderDialogs();
        var page = host.RenderPage();

        // Act: there is no data directory here, so nothing can be deleted.
        var click = page.Find("[data-testid=energy-device-checked]").ClickAsync();
        var question = dialogs.Find(".mud-message-box").TextContent;
        await dialogs.FindAll(".mud-message-box button").Single(button => button.TextContent.Contains("I have checked it", StringComparison.Ordinal)).ClickAsync();
        await click;

        // Assert
        Assert.Contains("is not given back anymore", question, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheSettingsHaveAMistake_ThenItIsSaidOnceWithWhatHappensToTheWallboxes()
    {
        // Arrange: the simulation and the control have found the same mistake.
        await using var host = CreateHost(ControlState.Error, new ControlNotice(ControlNoticeKind.InvalidConfiguration, "Tariff: ImportPrice is missing."));
        (host.Manager.Status, host.Manager.StatusMessage) = (ServiceStatus.Error, "Tariff: ImportPrice is missing.");
        host.Manager.Tariff.ImportPrice = null;

        // Act
        var page = host.RenderPage();

        // Assert
        Assert.Contains("\"What you pay\" is still needed in the settings.", page.Text("energy-error"), StringComparison.Ordinal);
        Assert.Contains("Until then, the energy manager controls nothing.", page.Text("energy-error"), StringComparison.Ordinal);
        Assert.Empty(page.FindAllById("energy-control-alert"));
    }

    private static EnergyPageTestHost CreateHost(ControlState state, ControlNotice notice)
    {
        var host = new EnergyPageTestHost(TestResults.Create());
        (host.Manager.Mode, host.Manager.IsEnabled) = (EnergyManagerMode.Active, state is not (ControlState.Off or ControlState.GivingBack));
        (host.Manager.Control, host.Manager.ControlNotices) = (state, [notice]);
        return host;
    }
}
