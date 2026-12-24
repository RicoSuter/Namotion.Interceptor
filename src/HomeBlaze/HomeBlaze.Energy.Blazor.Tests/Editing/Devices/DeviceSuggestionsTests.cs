using HomeBlaze.Energy.Blazor.Editing.Devices;
using HomeBlaze.Energy.Blazor.Editing.Drafts;
using HomeBlaze.Energy.Blazor.Tests.Testing;

namespace HomeBlaze.Energy.Blazor.Tests.Editing.Devices;

public class DeviceSuggestionsTests
{
    [Fact]
    public void WhenOneDeviceOfEachKindExists_ThenTheyAreChosenAndNoNumberIsInvented()
    {
        // Arrange
        var installation = new TestInstallation();
        var draft = EnergyManagerDraft.From(installation.Manager);

        // Act
        new DeviceSuggestions(installation.Values).Apply(draft);

        // Assert
        var battery = Assert.Single(draft.Site.Batteries);
        var load = Assert.Single(draft.Loads);
        Assert.Equal(("/Grid/MeasuredPower", true), (draft.Site.GridMeters[0].Path, draft.Site.GridMeters[0].IsSuggested));
        Assert.Equal(("/Battery/Power", "/Battery/BatteryLevel", true), (battery.PowerPath, battery.LevelPath, battery.IsSuggested));
        Assert.Equal((null, null, null), (battery.Capacity, battery.MaximumChargePower, battery.MaximumDischargePower));
        Assert.Equal(("Wallbox", "/Wallbox", true), (load.Name, load.ChargerPath, load.IsSuggested));
        Assert.Equal((null, null), (draft.Tariff.ImportPrice, draft.Tariff.ExportPrice));
    }

    [Theory]
    [InlineData(null, "Energy manager")]
    [InlineData("My house", "My house")]
    public void WhenTheEnergyManagerHasNoTitle_ThenItGetsOneForTheMenu(string? title, string expected)
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Manager.Title = title;
        var draft = EnergyManagerDraft.From(installation.Manager);

        // Act
        new DeviceSuggestions(installation.Values).Apply(draft);

        // Assert
        Assert.Equal(expected, draft.Title);
    }

    [Fact]
    public void WhenTheSolarSystemCannotBeRecognized_ThenItIsThereToBeFilledIn()
    {
        // Arrange
        var installation = new TestInstallation();
        var draft = EnergyManagerDraft.From(installation.Manager);

        // Act
        new DeviceSuggestions(installation.Values).Apply(draft);

        // Assert
        Assert.Null(Assert.Single(draft.Site.ProductionMeters).Path);
    }

    [Fact]
    public void WhenSeveralDevicesFit_ThenNoneIsChosen()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Solar.TotalExportedEnergy = 1m;
        installation.Add("SecondBattery", new TestBattery());
        installation.Add("SecondWallbox", new TestCharger());
        var draft = EnergyManagerDraft.From(installation.Manager);

        // Act
        new DeviceSuggestions(installation.Values).Apply(draft);

        // Assert
        Assert.Equal((null, false), (draft.Site.GridMeters[0].Path, draft.Site.GridMeters[0].IsSuggested));
        Assert.Empty(draft.Site.Batteries);
        Assert.Empty(draft.Loads);
    }

    [Fact]
    public void WhenAWallboxIsAdded_ThenItHasANameOfItsOwnAndComesFirstWithTheFirstOnes()
    {
        // Arrange
        var installation = new TestInstallation();
        var draft = EnergyManagerDraft.From(installation.Manager);
        draft.Loads.Add(new ChargerLoadDraft("Left 1") { Priority = 3 });

        // Act
        var first = DeviceSuggestions.CreateLoad(draft, new DeviceValue("/A", "Left [1]", Rank: 0));
        draft.Loads.Add(first);
        var second = DeviceSuggestions.CreateLoad(draft, new DeviceValue("/B", "/[]", Rank: 0));
        var third = DeviceSuggestions.CreateLoad(draft, new DeviceValue("/C", "Garage/left", Rank: 0));

        // Assert
        Assert.Equal(("Left 1 2", 3, false), (first.Name, first.Priority, first.IsSuggested));
        Assert.Equal(("Wallbox", "Garage left"), (second.Name, third.Name));
    }

    [Fact]
    public void WhenAnythingIsConfigured_ThenTheManagerIsNotEmpty()
    {
        // Arrange
        var installation = new TestInstallation();
        var isEmptyAtFirst = DeviceSuggestions.IsEmpty(installation.Manager);

        // Act
        installation.Manager.Tariff.ImportPrice = 0.3m;

        // Assert
        Assert.True(isEmptyAtFirst);
        Assert.False(DeviceSuggestions.IsEmpty(installation.Manager));
    }
}
