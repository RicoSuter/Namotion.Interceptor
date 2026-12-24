using Bunit;
using HomeBlaze.Energy.Blazor.Editing;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Simulation.Setup;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Energy.Blazor.Tests.Editing;

/// <summary>The dialog as a whole: what is missing, saving, and the settings of the file.</summary>
public class EnergyManagerEditComponentTests
{
    [Fact]
    public async Task WhenTheEnergyManagerIsNew_ThenTheDialogSaysWhatIsMissingAndShowsNoError()
    {
        // Act
        await using var host = new EditorTestHost(new TestInstallation());

        // Assert: one device of each kind is chosen, but nothing that only the owner knows.
        Assert.Equal(
            ["Solar power", "House battery: size", "House battery: charges with", "House battery: supplies", "What you pay", "What you get"], host.GetProblems());
        Assert.Empty(host.Editor.FindAll(".mud-input-error"));
        Assert.Equal("Grid, measured power", host.FindInput(EditSection.House, "Path").GetAttribute("value"));
        Assert.False(host.Editor.Instance.IsValid);
        Assert.Empty(host.Editor.FindAllById("energy-copy-period"));
    }

    [Fact]
    public async Task WhenEverythingIsFilledIn_ThenTheEnergyManagerHasItAfterSaving()
    {
        // Arrange
        var installation = new TestInstallation();
        await using var host = new EditorTestHost(installation);

        // Act: the solar system is removed, because the list cannot be searched without a browser.
        await host.ClickAsync("energy-remove");
        await host.TypeAsync(EditSection.House, "Capacity", "10");
        await host.TypeAsync(EditSection.House, "ReserveLevel", "10");
        await host.TypeAsync(EditSection.House, "MaximumChargePower", "5");
        await host.TypeAsync(EditSection.House, "MaximumDischargePower", "4,6");
        await host.TypeAsync(EditSection.Prices, "ImportPrice", "0,30");
        await host.TypeAsync(EditSection.Prices, "ExportPrice", "0.08");
        var wasValid = host.Editor.Instance.IsValid;
        await host.SaveAsync();

        // Assert
        Assert.True(wasValid);
        var manager = installation.Manager;
        var battery = Assert.Single(manager.Site.Batteries);
        Assert.Equal((10m, 0.1m, 5000m, 4600m), (battery.Capacity, battery.ReserveLevel, battery.MaximumChargePower, battery.MaximumDischargePower));
        Assert.Equal((0.30m, 0.08m), (manager.Tariff.ImportPrice, manager.Tariff.ExportPrice));
        Assert.Equal("/Wallbox", Assert.IsType<ChargerLoad>(manager.Loads["Wallbox"]).ChargerPath);
        Assert.Empty(host.GetProblems());
        Assert.False(host.Editor.Instance.IsDirty);
    }

    [Fact]
    public async Task WhenADeviceIsOffline_ThenTheDialogSaysItAndOtherSettingsCanBeSaved()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        installation.Remove("Grid");
        await using var host = new EditorTestHost(installation);

        // Act
        await host.TypeAsync(EditSection.Prices, "ImportPrice", "0.35");
        await host.SaveAsync();

        // Assert
        Assert.StartsWith("Nothing is at this address now", host.Editor.Text("energy-direction"), StringComparison.Ordinal);
        Assert.Equal(("/Grid/MeasuredPower", 0.35m), (installation.Manager.Site.GridMeters[0].Path, installation.Manager.Tariff.ImportPrice));
    }

    [Fact]
    public async Task WhenASettingHasADefault_ThenItsTextNamesTheOneOfTheManager()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();

        // Act
        await using var host = new EditorTestHost(installation);
        var texts = host.GetHelpTexts();

        // Assert
        Assert.Contains("Below this level the sun fills the house battery, above it the car comes first. Default: 40 %.", texts);
        Assert.Contains("From this level on, the house battery helps a car that already charges. Default: 100 %, which switches it off.", texts);
        Assert.Contains("A car that has started charges at least for so long. Default: 10 min.", texts);
        Assert.Contains("The results start with this day, or with the first recorded one. Default: the day 30 days ago.", texts);
    }

    [Fact]
    public async Task WhenTheFileChangesWhileTheDialogIsOpen_ThenItSaysSoAndKeepsTheFileUntilTheOwnerDecides()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        await using var host = new EditorTestHost(installation);
        await host.TypeAsync(EditSection.Prices, "ImportPrice", "0.5");
        var before = host.Editor.FindAllById("energy-edit-changed").Count;

        // Act
        installation.Manager.Tariff.ExportPrice = 0.12m;
        await host.Editor.WaitForElementAsync("[data-testid=energy-edit-changed]", TestTimeouts.Default);
        await Assert.ThrowsAsync<InvalidOperationException>(host.SaveAsync);
        var kept = (installation.Manager.Tariff.ImportPrice, installation.Manager.Tariff.ExportPrice);
        await host.ClickAsync("energy-edit-overwrite");
        var afterDecision = host.Editor.FindAllById("energy-edit-changed").Count;
        await host.SaveAsync();

        // Assert
        Assert.Equal((0, 0), (before, afterDecision));
        Assert.Equal((0.30m, 0.12m), kept);
        Assert.Equal((0.5m, 0.08m), (installation.Manager.Tariff.ImportPrice, installation.Manager.Tariff.ExportPrice));
        Assert.Empty(host.Editor.FindAllById("energy-edit-changed"));
    }

    [Fact]
    public async Task WhenTheOwnerLoadsTheChangedFile_ThenTheDialogShowsItAndCanBeSaved()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        await using var host = new EditorTestHost(installation);
        await host.TypeAsync(EditSection.Prices, "ImportPrice", "");
        installation.Manager.Tariff.ExportPrice = 0.12m;
        await host.Editor.WaitForElementAsync("[data-testid=energy-edit-changed]", TestTimeouts.Default);

        // Act
        await host.ClickAsync("energy-edit-reload");
        var shown = (host.FindInput(EditSection.Prices, "ImportPrice").GetAttribute("value"), host.FindInput(EditSection.Prices, "ExportPrice").GetAttribute("value"));
        var state = (host.Editor.Instance.IsValid, host.Editor.Instance.IsDirty);
        await host.TypeAsync(EditSection.Prices, "ImportPrice", "0.4");
        await host.SaveAsync();

        // Assert
        Assert.Equal(("0.30", "0.12"), shown);
        Assert.Equal((true, false), state);
        Assert.Equal((0.4m, 0.12m), (installation.Manager.Tariff.ImportPrice, installation.Manager.Tariff.ExportPrice));
        Assert.Empty(host.Editor.FindAllById("energy-edit-changed"));
    }

    [Fact]
    public async Task WhenTheFileHasSettingsThatCannotBeUsed_ThenTheyAreNamedBeforeSavingLosesThem()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Load("""
            {
              "$type": "HomeBlaze.Energy.EnergyManager",
              "site": { "gridMeters": [ { "path": "/Grid/MeasuredPower", "isInvertd": true } ] },
              "loads": { "Car": { "$type": "HomeBlaze.Energy.Loads.ChargerLoad", "chargerPath": "/Wallbox" } },
              "tariff": { "importPrice": 0.3, "exportPrice": 0.08 }
            }
            """);
        await using var host = new EditorTestHost(installation);
        var notice = host.Editor.Text("energy-edit-ignored");

        // Act
        await host.SaveAsync();

        // Assert
        Assert.Contains("There is no setting 'site.gridMeters[0].isInvertd'.", notice, StringComparison.Ordinal);
        Assert.Empty(host.Editor.FindAllById("energy-edit-ignored"));
        Assert.Empty(installation.Editor.GetIgnoredSettings());
        Assert.DoesNotContain("isInvertd", installation.Serialize(installation.Manager), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenNothingThatMattersIsChanged_ThenTheCalculationCanContinue()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        var before = CreateSetup(installation);
        await using var host = new EditorTestHost(installation);

        // Act
        await host.TypeAsync(EditSection.General, "Title", "Another title");
        await host.SaveAsync();
        var afterTitle = CreateSetup(installation);
        await host.TypeAsync(EditSection.Prices, "ImportPrice", "0.31");
        await host.SaveAsync();

        // Assert
        Assert.Equal("Another title", installation.Manager.Title);
        Assert.True(afterTitle.IsSameAs(before));
        Assert.False(CreateSetup(installation).IsSameAs(before));
    }

    [Fact]
    public async Task WhenADeviceChangesWhileTheDialogIsOpen_ThenSavingStillRejectsWhatTheManagerRejects()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        await using var host = new EditorTestHost(installation);
        await host.TypeAsync(EditSection.Prices, "ImportPrice", "0.5");
        installation.Add("Wallbox", new TestMeter());

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(host.SaveAsync);
        Assert.Equal("Wallbox: This is no wallbox. Choose one from the list.", exception.Message);
        Assert.Equal(0.30m, installation.Manager.Tariff.ImportPrice);
    }

    [Fact]
    public async Task WhenAProblemIsOpened_ThenItsSectionIsShown()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        installation.Manager.Tariff.ExportPrice = null;
        await using var host = new EditorTestHost(installation);
        var first = host.Editor.Find("section:not([hidden])").GetAttribute("aria-label");
        await host.ClickAsync("energy-edit-tab-general");

        // Act
        await host.ClickAsync("energy-edit-problem");

        // Assert: the dialog also opens where something is missing.
        Assert.Equal("Your prices", first);
        Assert.Equal("Your prices", host.Editor.Find("section:not([hidden])").GetAttribute("aria-label"));
    }

    [Fact]
    public async Task WhenAnotherSectionIsChosen_ThenItStartsAtItsTopButAProblemStartsAtItsField()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        installation.Manager.Tariff.ExportPrice = null;
        await using var host = new EditorTestHost(installation);

        // Act
        await host.ClickAsync("energy-edit-problem");
        var afterProblem = host.Scripts.Count(script => script == "scrollToTop");
        await host.ClickAsync("energy-edit-tab-house");

        // Assert
        Assert.Equal(0, afterProblem);
        Assert.Single(host.Scripts, script => script == "scrollToTop");
    }

    [Fact]
    public async Task WhenTheListOfTheSectionsIsOpenedOnAPhone_ThenItClosesWithTheChosenOne()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        await using var host = new EditorTestHost(installation);
        var (atFirst, isOpenAtFirst) = (host.Editor.Text("energy-edit-sections"), IsOpen());

        // Act
        await host.ClickAsync("energy-edit-sections");
        var isOpen = IsOpen();
        await host.ClickAsync("energy-edit-tab-prices");

        // Assert: the button that was pressed is hidden now, so the section gets the focus.
        Assert.Equal("Your house , complete 1 of 7", atFirst);
        Assert.Equal((false, true, false), (isOpenAtFirst, isOpen, IsOpen()));
        Assert.Equal("Your prices , complete 3 of 7", host.Editor.Text("energy-edit-sections"));
        Assert.Equal("energy-edit-heading-Prices", host.FocusedFields.Last());

        bool IsOpen() => host.Editor.Find("[data-testid=energy-edit-sections]").GetAttribute("aria-expanded") == "true";
    }

    [Fact]
    public async Task WhenTheListOfTheSectionsIsLeft_ThenItClosesAndTheSectionStays()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        await using var host = new EditorTestHost(installation);
        await host.ClickAsync("energy-edit-sections");

        // Act: with Escape, or with a tap or the focus somewhere else. The browser tells it.
        await host.Editor.InvokeAsync(host.Editor.Instance.CloseOverlays);

        // Assert
        Assert.Equal("false", host.Editor.Find("[data-testid=energy-edit-sections]").GetAttribute("aria-expanded"));
        Assert.StartsWith("Your house", host.Editor.Text("energy-edit-sections"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenAllSettingsAreShown_ThenTheSameThingHasTheSameWordAndNoFieldHasTheNameOfItsHeading()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        installation.Manager.Circuits = new Dictionary<string, CircuitConfiguration> { ["Garage"] = new() };
        installation.Manager.Tariff.Windows = [new TariffWindowConfiguration { To = new TimeOnly(6, 0), ImportPrice = 0.2m }];

        // Act
        await using var host = new EditorTestHost(installation);

        // Assert
        var text = host.Editor.Find("[data-testid=energy-editor]").Text();
        Assert.DoesNotMatch("(?i)charging station|charger|wires?\\b", text);
        Assert.Contains("Add the remaining times", text, StringComparison.Ordinal);
        var headings = host.Editor.FindAll("h2, h3, summary").Select(heading => heading.Text()).ToArray();
        Assert.Empty(host.Editor.FindAll("label").Select(label => label.Text()).Intersect(headings));
    }

    [Fact]
    public async Task WhenTheValidityChanges_ThenTheHostIsToldOnce()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        await using var host = new EditorTestHost(installation);
        var changes = new List<bool>();
        host.Editor.Instance.IsValidChanged += changes.Add;

        // Act
        await host.TypeAsync(EditSection.Prices, "ImportPrice", "");
        await host.TypeAsync(EditSection.Prices, "ExportPrice", "");
        await host.TypeAsync(EditSection.Prices, "ImportPrice", "1");
        await host.TypeAsync(EditSection.Prices, "ExportPrice", "1");

        // Assert
        Assert.Equal([false, true], changes);
    }

    private static SimulationSetup CreateSetup(TestInstallation installation) =>
        new SimulationSetupBuilder(installation.Manager, new RecordedPaths(installation.Resolver, installation.Manager), TimeZoneInfo.Utc)
            .Build(installation.Time.GetUtcNow());
}
