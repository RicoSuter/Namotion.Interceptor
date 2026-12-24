using System.Globalization;
using HomeBlaze.Energy.Control.Notices;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing.Control;

namespace HomeBlaze.Energy.Tests.Control;

/// <summary>What the control tells the page, which says it in its own words.</summary>
public class ControlNoticeTests
{
    private const string Number = "123";
    private const string OtherNumber = "456";

    [Fact]
    public async Task WhenAnotherChargerIsAtThePlaceOfAPausedOne_ThenTheOwnerCanSayThatHeHasCheckedIt()
    {
        // Arrange
        await using var house = await StartWithPausedCarAsync();
        Replace(house, OtherNumber);
        house.Manager.IsEnabled = false;
        await house.RunAsync(5);
        var notice = Assert.Single(house.Manager.ControlNotices);

        // Act
        LeftDevices.Forget(house.Manager, house.Registry, house.Data.DataDirectory, notice.DeviceKey!);
        await house.StepAsync();

        // Assert
        Assert.Equal((ControlNoticeKind.Warning, true), (notice.Kind, notice.Text.StartsWith($"The wallbox with the serial number {Number} cannot be found.", StringComparison.Ordinal)));
        Assert.Empty(house.Manager.ControlNotices);
        Assert.Empty(house.Load.ControlNotices);
        Assert.Empty(house.Data.GetDeviceFiles());
        Assert.Equal(string.Empty, house.TakeCommands());
    }

    [Fact]
    public async Task WhenAPausedChargerIsGone_ThenTheManagerNamesItUntilItIsForgotten()
    {
        // Arrange: without a load, nobody else can tell it.
        await using var house = await StartWithPausedCarAsync();
        house.Remove("Car");
        house.RemoveLoad("Car");
        await house.RunAsync(5);
        var notice = Assert.Single(house.Manager.ControlNotices, notice => notice.DeviceKey is not null);

        // Act
        LeftDevices.Forget(house.Manager, house.Registry, house.Data.DataDirectory, notice.DeviceKey!);
        await house.StepAsync();

        // Assert
        Assert.StartsWith($"The wallbox with the serial number {Number} cannot be found.", notice.Text, StringComparison.Ordinal);
        Assert.Equal("/Car", notice.Details);
        Assert.DoesNotContain(house.Manager.ControlNotices, notice => notice.DeviceKey is not null);
        Assert.Empty(house.Data.GetDeviceFiles());
    }

    [Fact]
    public async Task WhenTheChargerIsThereAgain_ThenItsChangesAreNotForgotten()
    {
        // Arrange
        await using var house = await StartWithPausedCarAsync();
        var key = Assert.Single(house.Registry.GetStore(house.Data.DataDirectory).Loads).Key;

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => LeftDevices.Forget(house.Manager, house.Registry, house.Data.DataDirectory, key));
        Assert.Single(house.Data.GetDeviceFiles());
    }

    [Fact]
    public async Task WhenAnotherChargerAnswers_ThenTheNoticeSaysUntilWhenItIsLeftAlone()
    {
        // Arrange: a computer whose language has times such as "2:35 PM", which no other part of the page shows.
        CultureInfo.CurrentCulture = new CultureInfo("en-US");
        await using var house = await StartWithPausedCarAsync();
        Replace(house, OtherNumber);
        var until = house.Now.AddSeconds(30).AddMinutes(15);

        // Act
        await house.RunAsync(5);

        // Assert
        Assert.Contains(
            house.Load.ControlNotices,
            notice => notice.Text == $"Another wallbox has answered at its place. The energy manager controls it from {until:HH:mm} on.");
    }

    [Fact]
    public async Task WhenTheMeterIsGone_ThenTheManagerSaysWhichOne()
    {
        // Arrange
        await using var house = await StartWithPausedCarAsync();
        house.IsGridReachable = false;

        // Act
        await house.RunUntilAsync(() => house.Manager.Control == ControlState.DataMissing);

        // Assert
        var notice = Assert.Single(house.Manager.ControlNotices);
        Assert.Equal((ControlNoticeKind.SurplusUnknown, "Grid meter 1 ('/Grid/Meter/Power') is offline."), (notice.Kind, notice.Details));
        Assert.Equal(
            "The energy manager does not know how much solar power is left over. Grid meter 1 is offline. Until this is solved, your cars charge at once, also from the grid.",
            notice.Text);
        Assert.Contains(house.Load.ControlNotices, notice => notice.Text == "The spare solar power is not known, so it may charge at once.");
    }

    [Fact]
    public async Task WhenTheControlIsOff_ThenTheWarningAboutTheCableHasItsPowers()
    {
        // Arrange: two wallboxes with 16 A each on 20 A.
        await using var house = new ControlledHouse("First", "Second");
        house.SetCable(20m);

        // Act
        house.Manager.IsEnabled = false;
        await house.StepAsync();

        // Assert
        var notice = Assert.Single(house.Manager.ControlNotices);
        Assert.Equal(
            (ControlNoticeKind.CircuitUnprotected, "\"Cable\" carries 13.8 kW, but the wallboxes on it can draw 22.1 kW. Nothing limits them while the energy manager is off."),
            (notice.Kind, notice.Text.Replace(',', '.').Replace("kW. but", "kW, but", StringComparison.Ordinal)));
    }

    private static void Replace(ControlledHouse house, string number) => house.Charger.SerialNumber = number;

    private static async Task<ControlledHouse> StartWithPausedCarAsync()
    {
        var house = new ControlledHouse();
        house.Charger.SerialNumber = Number;
        house.Charger.Poll();
        await house.RunUntilAsync(() => house.Charger.Situation.IsPaused);
        await house.RunAsync(5);
        house.TakeCommands();
        return house;
    }
}
