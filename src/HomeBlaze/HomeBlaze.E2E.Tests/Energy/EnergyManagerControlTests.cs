using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.E2E.Tests.Infrastructure;
using HomeBlaze.E2E.Tests.Models;
using HomeBlaze.Energy;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Site;
using HomeBlaze.Samples;
using Microsoft.Playwright;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.E2E.Tests.Energy;

/// <summary>
/// E2E tests for switching the control on and off on the page, with the simulated wallboxes of the demo that ships with the application. Nothing in it is a
/// real device. Only what the browser can prove: giving a wallbox back takes 3 minutes of real time, and the build ends a test after 5.
/// What the control does in every other case is proven with a fake clock.
/// </summary>
[Collection(nameof(PlaywrightCollection))]
[Trait("Category", "Integration")]
public class EnergyManagerControlTests(PlaywrightFixture fixture, EnergyDemoFixture demo) : IClassFixture<EnergyDemoFixture>
{
    // The control decides every 30 s, sends at most one command a minute and waits until the wallbox has shown it.
    private const float ControlTimeout = 240_000;

    [Fact]
    public async Task WhenTheOwnerCancels_ThenNothingIsSwitchedOn()
    {
        // Arrange
        var page = await fixture.OpenSubjectPageAsync(demo.ManagerPath);

        // Act
        await page.GetByTestId("energy-control-start").ClickAsync();
        await Assertions.Expect(page.GetByTestId("energy-control-wallbox")).ToHaveCountAsync(2);
        await page.GetByTestId("energy-control-cancel").ClickAsync();
        await Assertions.Expect(page.GetByTestId("energy-control-dialog")).ToBeHiddenAsync();

        // Assert
        await Assertions.Expect(page.GetByTestId("energy-control-label")).ToHaveTextAsync("Simulation, nothing is controlled");
        Assert.Equal((EnergyManagerMode.Simulation, false), (demo.Manager.Mode, demo.Manager.IsEnabled));
    }

    [Fact]
    public async Task WhenTheOwnerLetsItControlTheWallboxes_ThenTheyFollowTheSunUntilHeGoesBack()
    {
        // Arrange: the house buys what the car draws and the sun does not deliver, and there is less sun than the car could take. The simulated wallbox shows
        // every change at once, unlike one behind a cloud.
        var charger = demo.House.Chargers["Left"];
        await KeepCarsAwayAsync();
        charger.PlugIn(17m);
        await WaitForAsync(() => charger is { IsCharging: true, ControlStatus: VehicleChargerControlStatus.Available }, "The car did not charge");
        var limit = charger.ChargingCurrentLimit;
        var (meterName, meter) = await fixture.AddSubjectToRootAsync<GridMeterSubject>();
        await using var measuring = new Timer(
            _ => (meter.MeasuredPower, meter.LastUpdated) = (400m + (charger.ChargingPower ?? 0m) - 8000m, DateTimeOffset.UtcNow),
            state: null, TimeSpan.Zero, TimeSpan.FromSeconds(1));
        demo.Manager.Site = new EnergySite { GridMeters = [new PowerMeterReference { Path = $"/{meterName}/{nameof(meter.MeasuredPower)}" }] };
        ((ChargerLoad)demo.Manager.Loads["Left"]).ReportingDelay = TimeSpan.FromSeconds(5);
        var page = await fixture.OpenSubjectPageAsync(demo.ManagerPath);
        var label = page.GetByTestId("energy-control-label");
        var wallbox = page.GetByTestId("energy-live").Filter(new() { HasText = "Charger left" });
        try
        {
            // Act
            await page.GetByTestId("energy-control-start").ClickAsync();
            await page.GetByTestId("energy-control-confirm").ClickAsync();

            // Assert
            await Assertions.Expect(label).ToHaveTextAsync("Controls your wallboxes", new() { Timeout = ControlTimeout });
            await WaitForAsync(() => charger.ChargingPower is > 4000m and < 8000m, "The car did not follow the sun");
            await Assertions.Expect(wallbox).ToContainTextAsync("There is enough spare solar power.", new() { Timeout = ControlTimeout });

            // Act
            await page.GetByTestId("energy-control-stop").ClickAsync();

            // Assert: it is given back as it was.
            await Assertions.Expect(label).ToHaveTextAsync("Gives your wallboxes back", new() { Timeout = ControlTimeout });
            await Assertions.Expect(label).ToHaveTextAsync("Simulation, nothing is controlled", new() { Timeout = ControlTimeout });
            Assert.Equal((false, limit), (charger.IsPaused, charger.ChargingCurrentLimit));
            Assert.All(demo.Manager.Loads.Values, load => Assert.Equal(LoadControlState.NotControlled, load.Control));
        }
        finally
        {
            (demo.Manager.Mode, demo.Manager.IsEnabled) = (EnergyManagerMode.Simulation, false);
            await WaitForAsync(() => demo.Manager.Control == ControlState.Off, "The wallboxes were not given back");
            fixture.RemoveSubjectFromRoot(meterName, meter);
        }
    }

    // Whatever the time of day is: no car comes or leaves while the test runs, and only the one that it plugs in is there. In the evening the one of the other
    // wallbox would be, which shares the sun and the cable and is given back much later.
    private async Task KeepCarsAwayAsync()
    {
        var now = TimeOnly.FromDateTime(DateTime.Now);
        foreach (var charger in demo.House.Chargers.Values)
        {
            (charger.ArrivalTime, charger.DepartureTime) = (now.AddHours(10), now.AddHours(12));
            if (charger.IsPluggedIn == true)
            {
                charger.Unplug();
                await WaitForAsync(() => charger.IsPluggedIn == false, "The car was not unplugged");
            }
        }
    }

    private Task WaitForAsync(Func<bool> condition, string message) => AsyncTestHelpers.WaitUntilAsync(condition, () => $"{message}: {Describe()}", TimeSpan.FromMilliseconds(ControlTimeout));

    private string Describe()
    {
        var (load, charger) = (demo.Manager.Loads["Left"], demo.House.Chargers["Left"]);
        return $"{demo.Manager.Control} {demo.Manager.ControlMessage}, {load.Control} {load.RequestedPower} W {load.ControlReason} {load.ControlMessage}, "
            + $"{charger.ChargingPower} W, {charger.ChargingCurrentLimit} A, paused: {charger.IsPaused}, plugged in: {charger.IsPluggedIn}";
    }
}
