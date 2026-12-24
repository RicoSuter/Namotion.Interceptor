using Bunit;
using HomeBlaze.Energy.Blazor.Editing;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using Namotion.Interceptor;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Energy.Blazor.Tests.Editing.House;

/// <summary>The section "Your house" of the dialog.</summary>
public class HouseSettingsTests
{
    [Fact]
    public async Task WhenTheDirectionIsTurnedAround_ThenTheTextChangesAtOnceAndIsSaved()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        await using var host = new EditorTestHost(installation);
        var before = host.Editor.Text("energy-direction");

        // Act
        await host.Editor.FindAll("input[data-testid=energy-field-IsInverted]")[0].ChangeAsync(true);
        var after = host.Editor.Text("energy-direction");
        await host.SaveAsync();

        // Assert
        Assert.StartsWith("Now importing 1.2 kW", before, StringComparison.Ordinal);
        Assert.StartsWith("Now exporting 1.2 kW", after, StringComparison.Ordinal);
        Assert.True(installation.Manager.Site.GridMeters[0].IsInverted);
    }

    [Fact]
    public async Task WhenAMeterReportsANewValue_ThenTheDialogShowsIt()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        await using var host = new EditorTestHost(installation);

        // Act
        installation.Grid.MeasuredPower = -3400m;

        // Assert
        await host.Editor.WaitForAssertionAsync(
            () => Assert.StartsWith("Now exporting 3.4 kW", host.Editor.Text("energy-direction"), StringComparison.Ordinal), TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenTheMeterIsNotConnectedOrItsValueIsOld_ThenTheDialogDoesNotSayNow()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        var gateway = new TestGateway { Meter = new TestMeter() };
        installation.Add("Gateway", gateway);
        using (SubjectChangeContext.WithChangedTimestamp(installation.Time.GetUtcNow()))
        {
            gateway.Meter.MeasuredPower = 1200m;
        }

        installation.Manager.Site.GridMeters[0].Path = "/Gateway/Meter/MeasuredPower";
        await using var host = new EditorTestHost(installation);
        var now = host.Editor.Text("energy-direction");

        // Act
        installation.Time.Advance(TimeSpan.FromMinutes(25));
        await host.Editor.WaitForAssertionAsync(() => Assert.DoesNotContain("Now", host.Editor.Text("energy-direction"), StringComparison.Ordinal), TestTimeouts.Default);
        var old = host.Editor.Text("energy-direction");
        gateway.IsConnected = false;
        await host.Editor.WaitForAssertionAsync(() => Assert.Contains("not connected", host.Editor.Text("energy-direction"), StringComparison.Ordinal), TestTimeouts.Default);

        // Assert
        Assert.StartsWith("Now importing 1.2 kW", now, StringComparison.Ordinal);
        Assert.StartsWith("25 min ago: importing 1.2 kW", old, StringComparison.Ordinal);
        Assert.StartsWith("The device is not connected", host.Editor.Text("energy-direction"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenOnlyThePowerChanges_ThenAScreenReaderReadsNothingNew()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        await using var host = new EditorTestHost(installation);
        var before = host.Editor.Text("energy-direction-status");

        // Act
        installation.Grid.MeasuredPower = 1500m;
        await host.Editor.WaitForAssertionAsync(() => Assert.Contains("1.5 kW", host.Editor.Text("energy-direction"), StringComparison.Ordinal), TestTimeouts.Default);
        var samePower = host.Editor.Text("energy-direction-status");
        installation.Grid.MeasuredPower = -1500m;
        await host.Editor.WaitForAssertionAsync(() => Assert.Contains("Now exporting", host.Editor.Text("energy-direction"), StringComparison.Ordinal), TestTimeouts.Default);

        // Assert
        Assert.Equal(("Now importing", "Now importing"), (before, samePower));
        Assert.Equal("Now exporting", host.Editor.Text("energy-direction-status"));
        Assert.Equal("status", host.Editor.FindAllById("energy-direction-status")[0].GetAttribute("role"));
    }

    [Fact]
    public async Task WhenANewManagerGetsTheSolarSystemAtNight_ThenTheDialogSeesThatItDoesNotContainTheBattery()
    {
        // Arrange: the battery supplies 1.5 kW and the solar value is 0.
        var installation = new TestInstallation();
        (installation.Grid.MeasuredPower, installation.Solar.MeasuredPower, installation.Battery.Power) = (0m, 0m, 1500m);
        await using var host = new EditorTestHost(installation);
        var before = IsBatteryIncluded(host);

        // Act
        await ChooseAsync(host, index: 1, "/Solar/MeasuredPower");
        var chosen = IsBatteryIncluded(host);
        var note = host.Editor.FindAllById("energy-suggestion").Select(element => element.Text()).ToArray();
        await host.Editor.Find("input[data-testid=energy-field-ProductionIncludesBattery]").ChangeAsync(true);
        await host.TypeAsync(EditSection.House, "Capacity", "10");

        // Assert: what the owner has chosen stays.
        Assert.Equal((true, false), (before, chosen));
        Assert.Contains("Chosen for you from the present values. Please check it.", note);
        Assert.True(IsBatteryIncluded(host));
        Assert.Single(host.Editor.FindAllById("energy-solar-battery-hint"));
    }

    [Fact]
    public async Task WhenTheOwnerClicksBeforeHeSeesWhatTheDialogHasChosen_ThenItIsStillAsHeWantsIt()
    {
        // Arrange: in the evening the dialog switches it off, together with the choice of the solar value.
        var installation = new TestInstallation();
        (installation.Grid.MeasuredPower, installation.Solar.MeasuredPower, installation.Battery.Power) = (0m, 0m, 1500m);
        await using var host = new EditorTestHost(installation);
        await ChooseAsync(host, index: 1, "/Solar/MeasuredPower");
        Assert.False(IsBatteryIncluded(host));

        // Act: his browser still showed it on, so it sends that he has switched it off.
        await host.Editor.Find("input[data-testid=energy-field-ProductionIncludesBattery]").ChangeAsync(false);

        // Assert
        Assert.False(IsBatteryIncluded(host));
    }

    [Fact]
    public async Task WhenThePresentValuesContradictASetting_ThenTheSectionIsNotComplete()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        await using var host = new EditorTestHost(installation);
        var before = host.Editor.Text("energy-edit-tab-house");

        // Act: the night begins while the dialog is open.
        (installation.Grid.MeasuredPower, installation.Solar.MeasuredPower, installation.Battery.Power) = (0m, 0m, 1500m);

        // Assert
        await host.Editor.WaitForAssertionAsync(() => Assert.Equal("Your house , please check", host.Editor.Text("energy-edit-tab-house")), TestTimeouts.Default);
        Assert.Equal("Your house , complete", before);
        Assert.True(host.Editor.Instance.IsValid);
    }

    [Fact]
    public async Task WhenANumberIsHardlyMeant_ThenAHintSaysSoAndItCanBeSaved()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        await using var host = new EditorTestHost(installation);

        // Act
        await host.TypeAsync(EditSection.House, "MaximumChargePower", "5000");

        // Assert
        Assert.Contains("5000 kW is very much. If it is in watts, enter 5.", host.Editor.Text("energy-edit-house"), StringComparison.Ordinal);
        Assert.True(host.Editor.Instance.IsValid);
    }

    [Fact]
    public async Task WhenTheVoltageIsAnother_ThenThePowersNextToTheCurrentsFollowItAtOnceAndItIsSaved()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        var load = (ChargerLoad)installation.Manager.Loads["Car"];
        (load.Phases, load.Circuit) = (1, "Garage");
        installation.Manager.Circuits = new Dictionary<string, CircuitConfiguration> { ["Garage"] = new() { MaximumCurrent = 20m } };
        await using var host = new EditorTestHost(installation, "de-DE");
        var atFirst = host.GetHelpTexts();

        // Act
        await host.TypeAsync(EditSection.House, "Voltage", "240,5");
        var texts = host.GetHelpTexts();
        await host.SaveAsync();

        // Assert
        Assert.Contains("230 in most countries, 240 in the US and Canada (with one phase), 200 in Japan. Default: 230 V.", atFirst);
        Assert.Contains(atFirst, text => text.Contains("16 A, about 3,7 kW with one phase.", StringComparison.Ordinal));
        Assert.Contains(texts, text => text.Contains("16 A, about 3,8 kW with one phase.", StringComparison.Ordinal));
        Assert.Contains(texts, text => text.Contains("20 A, about 4,8 kW with one phase.", StringComparison.Ordinal));
        Assert.Equal(240.5m, installation.Manager.Site.Voltage);
    }

    [Fact]
    public async Task WhenADeviceIsSearched_ThenTheListShowsItsPresentValueAndAddress()
    {
        // Arrange
        await using var host = new EditorTestHost(new TestInstallation());

        // Act
        await host.TypeAsync(EditSection.House, "Path", "solar", index: 1);
        host.Installation.Time.Advance(TimeSpan.FromSeconds(1)); // It searches when the owner stops typing.
        await host.Popovers.WaitForElementAsync("[data-testid=energy-device]", TestTimeouts.Default);

        // Assert
        Assert.Equal("Solar, measured power 3.4 kW (/Solar/MeasuredPower)", host.Popovers.FindAllById("energy-device")[0].Text());
    }

    [Fact]
    public async Task WhenATextIsNoNumber_ThenItBlocksSavingUntilItIsOne()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        await using var host = new EditorTestHost(installation);

        // Act
        await host.TypeAsync(EditSection.House, "Capacity", "ten");
        var (isValid, problems) = (host.Editor.Instance.IsValid, host.GetProblems());
        await host.TypeAsync(EditSection.House, "Capacity", "11");

        // Assert
        Assert.False(isValid);
        Assert.Equal(["Size"], problems);
        Assert.True(host.Editor.Instance.IsValid);
    }

    [Fact]
    public async Task WhenAFieldWithAnAddressGetsTheFocus_ThenNoScriptTakesTheFocusLater()
    {
        // Arrange
        await using var host = new EditorTestHost(new TestInstallation());
        var before = host.Scripts.ToArray();

        // Act: a script that arrives after the owner has gone on would bring the focus back.
        await host.FindInput(EditSection.House, "Path").FocusAsync(new());

        // Assert
        Assert.Equal(before, host.Scripts);
    }

    [Fact]
    public async Task WhenADirectionIsWrongForABatteryInTheSolarValue_ThenTheHintFollowsEveryEdit()
    {
        // Arrange: at night the battery supplies 1.5 kW, which a solar value that contains it would show.
        var installation = new TestInstallation();
        installation.Configure();
        (installation.Grid.MeasuredPower, installation.Solar.MeasuredPower, installation.Battery.Power) = (0m, 0m, 1500m);
        await using var host = new EditorTestHost(installation);
        var first = host.Editor.FindAllById("energy-solar-battery-hint").Count;

        // Act
        await host.Editor.FindAll("input[data-testid=energy-field-IsInverted]")[2].ChangeAsync(true);
        var afterDirection = host.Editor.FindAllById("energy-solar-battery-hint").Count;
        await host.Editor.FindAll("input[data-testid=energy-field-IsInverted]")[2].ChangeAsync(false);
        await host.Editor.Find("input[data-testid=energy-field-ProductionIncludesBattery]").ChangeAsync(false);

        // Assert: charging with 1.5 kW from nowhere only fits a solar value with the battery, which is what is chosen.
        Assert.Equal((1, 0), (first, afterDirection));
        Assert.Empty(host.Editor.FindAllById("energy-solar-battery-hint"));
    }

    [Fact]
    public async Task WhenTheRemovedBatteryHadAWrongText_ThenItNoLongerBlocksSaving()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        await using var host = new EditorTestHost(installation);
        await host.TypeAsync(EditSection.House, "Capacity", "ten");

        // Act
        await host.ClickAsync("energy-remove", index: 1);

        // Assert
        Assert.Empty(host.Editor.FindAllById("energy-battery"));
        Assert.True(host.Editor.Instance.IsValid);
    }

    [Fact]
    public async Task WhenAFieldWithADefaultIsEmptied_ThenTheDefaultApplies()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        installation.Manager.Site.PriorityLevel = 0.8m;
        await using var host = new EditorTestHost(installation);

        // Act
        await host.TypeAsync(EditSection.House, "PriorityLevel", "");
        var shown = host.FindInput(EditSection.House, "PriorityLevel").GetAttribute("value");
        await host.SaveAsync();

        // Assert
        Assert.Equal("", shown);
        Assert.Equal(0.4m, installation.Manager.Site.PriorityLevel);
    }

    private static bool IsBatteryIncluded(EditorTestHost host) =>
        host.Editor.Find("input[data-testid=energy-field-ProductionIncludesBattery]").HasAttribute("checked");

    private static async Task ChooseAsync(EditorTestHost host, int index, string path)
    {
        await host.TypeAsync(EditSection.House, "Path", path, index);
        host.Installation.Time.Advance(TimeSpan.FromSeconds(1)); // It searches when the owner stops typing.
        var device = await host.Popovers.WaitForElementAsync("[data-testid=energy-device]", TestTimeouts.Default);
        await device.ClickAsync();
    }
}
