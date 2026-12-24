using Bunit;
using HomeBlaze.Energy.Blazor.Editing;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using SteerableCharger = HomeBlaze.Energy.Tests.Testing.Graph.SteerableCharger;

namespace HomeBlaze.Energy.Blazor.Tests.Editing.Wallboxes;

/// <summary>The section "Your wallboxes" of the dialog.</summary>
public class WallboxSettingsTests
{
    [Fact]
    public async Task WhenACurrentIsEntered_ThenThePowerIsNextToIt()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        ((ChargerLoad)installation.Manager.Loads["Car"]).Phases = 1;
        installation.Manager.Circuits = new Dictionary<string, CircuitConfiguration> { ["Garage"] = new() };
        await using var host = new EditorTestHost(installation);
        var atFirst = host.GetHelpTexts();

        // Act
        await host.TypeAsync(EditSection.Wallboxes, "MaximumCurrent", "10");
        await host.TypeAsync(EditSection.Cables, "MaximumCurrent", "20");
        var texts = host.GetHelpTexts();

        // Assert: nothing hangs on the cable, so nobody knows how many phases count.
        Assert.Contains("In each phase, from 6 A. 16 A, about 3.7 kW with one phase. Default: what the wallbox reports, otherwise 16 A.", atFirst);
        Assert.Contains("The number on its fuse. Empty: no limit.", atFirst);
        Assert.Contains("In each phase, from 6 A. 10 A, about 2.3 kW with one phase. Default: what the wallbox reports, otherwise 16 A.", texts);
        Assert.Contains("The number on its fuse. Empty: no limit.", texts);
    }

    [Fact]
    public async Task WhenAWallboxStartsAtTenAmperes_ThenLessIsRefusedAndNeverSent()
    {
        // Arrange
        var installation = new TestInstallation();
        var charger = new SteerableCharger(installation.Time) { MinimumChargingCurrentLimit = 10m };
        installation.Add("Wallbox", charger);
        installation.Configure();
        await using var host = new EditorTestHost(installation);
        var help = host.GetHelpTexts();

        // Act
        await host.TypeAsync(EditSection.Wallboxes, "MaximumCurrent", "8");
        var (isValid, section) = (host.Editor.Instance.IsValid, host.Editor.Text("energy-edit-wallboxes"));
        await host.TypeAsync(EditSection.Wallboxes, "MaximumCurrent", "12");
        await host.SaveAsync();
        var load = ((ChargerLoad)installation.Manager.Loads["Car"]).FindLoad();
        var model = load.GetControlStatus(LoadChanges.None).PowerModel;

        // While it does not say it, the last one counts.
        charger.MinimumChargingCurrentLimit = null;
        var saved = LoadChanges.None;
        for (var reading = 0; reading < 2; reading++)
        {
            await load.ApplyAsync(LoadSetpoint.OfPower(8 * 690m), saved, SaveAsync, CancellationToken.None);
            installation.Time.Advance(ChargerLoad.MaximumReportingDelay);
            charger.Poll();
        }

        // Assert
        Assert.False(isValid);
        Assert.Contains("Enter 10 A or more. This wallbox offers no less.", section, StringComparison.Ordinal);
        Assert.Contains(help, text => text.StartsWith("In each phase, from 10 A.", StringComparison.Ordinal));
        Assert.Equal((10 * 690m, 12 * 690m), (model?.MinimumPower, model?.MaximumPower));
        Assert.Equal(["10 A"], charger.Commands);

        Task SaveAsync(LoadChanges changes, CancellationToken cancellationToken)
        {
            saved = changes;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task WhenTheControlOfAWallboxIsSet_ThenItIsSaved()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        await using var host = new EditorTestHost(installation);
        var section = host.Editor.Text("energy-edit-wallboxes");

        // Act
        var field = host.Editor.Find("[data-testid=energy-field-ReturnToOptimizeOnUnplug]");
        await (field.LocalName == "input" ? field : field.QuerySelector("input")!).ChangeAsync(false);
        await host.SaveAsync();

        // Assert
        Assert.Contains("While the energy manager controls it", section, StringComparison.Ordinal);
        Assert.Contains("Default: Charge at once, as today.", section, StringComparison.Ordinal);
        Assert.Contains("Default: Leave it paused for this car.", section, StringComparison.Ordinal);
        Assert.False(((ChargerLoad)installation.Manager.Loads["Car"]).ReturnToOptimizeOnUnplug);
    }

    [Fact]
    public async Task WhenASecondWallboxBecomesLessImportant_ThenTheGroupsShowIt()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Add("Second", new TestCharger { Title = "Carport" });
        installation.Configure();
        installation.Manager.Loads = new Dictionary<string, FlexibleLoadAdapter>(installation.Manager.Loads) { ["Second"] = new ChargerLoad { ChargerPath = "/Second" } };
        await using var host = new EditorTestHost(installation);
        var before = host.Editor.FindAllById("energy-wallbox-group").Select(group => group.Text()).ToArray();

        // Act
        await host.ClickAsync("energy-wallbox-down", index: 0);
        var after = host.Editor.FindAllById("energy-wallbox-group").Select(group => group.Text()).ToArray();
        var names = host.Editor.FindAllById("energy-wallbox-name").Select(name => name.Text()).ToArray();
        await host.SaveAsync();

        // Assert
        Assert.Equal(["They share the sun evenly"], before);
        Assert.Equal(["Gets the sun first", "Gets what is left"], after);
        Assert.Equal(["Carport", "Wallbox"], names);
        Assert.Equal((2, 1), (installation.Manager.Loads["Car"].Priority, installation.Manager.Loads["Second"].Priority));
    }

    [Fact]
    public async Task WhenAWallboxHasNeitherAnAddressNorAName_ThenItsCardStillHasATitle()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        await using var host = new EditorTestHost(installation);

        // Act
        await host.TypeAsync(EditSection.Wallboxes, "Name", "");
        await host.TypeAsync(EditSection.Wallboxes, "ChargerPath", "");

        // Assert: an empty one would also move the fields below it.
        Assert.Equal("Wallbox without a name", host.Editor.Text("energy-wallbox-name"));
    }

    [Fact]
    public async Task WhenAWallboxIsRemoved_ThenASecondPressOfTheSameKeyRemovesNoOther()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Add("Second", new TestCharger { Title = "Carport" });
        installation.Configure();
        installation.Manager.Loads = new Dictionary<string, FlexibleLoadAdapter>(installation.Manager.Loads) { ["Second"] = new ChargerLoad { ChargerPath = "/Second" } };
        await using var host = new EditorTestHost(installation);

        // Act
        await host.ClickAsync("energy-remove-wallbox");

        // Assert: the line that opens the settings of the next one.
        Assert.Equal(host.Editor.Find("[data-testid=energy-wallbox-details] > summary").Id, host.FocusedFields.Last());
    }
}
