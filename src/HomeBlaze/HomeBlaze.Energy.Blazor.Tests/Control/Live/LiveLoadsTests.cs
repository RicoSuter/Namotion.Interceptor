using Bunit;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Control.Notices;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Energy.Blazor.Tests.Control.Live;

/// <summary>What each wallbox does now and why, while the energy manager controls it or gives it back. It is 14:03.</summary>
public class LiveLoadsTests
{
    private const string Sun = "There is enough spare solar power.";

    [Theory]
    [InlineData(5520, 5400, LoadReasonKind.OnSurplus, null, "Charging at 5.4 kW " + Sun)]
    [InlineData(5520, 5400, LoadReasonKind.StoppingSoon, 4, "Charging at 5.4 kW There is too little spare solar power. It pauses at 14:07 unless the sun comes back.")]
    [InlineData(4140, 4100, LoadReasonKind.KeptRunning, 6, "Charging at 4.1 kW There is too little spare solar power, but it has just started and first charges for some minutes. It can pause from 14:09 on.")]
    [InlineData(4140, 4100, LoadReasonKind.OnBattery, null, "Charging at 4.1 kW There is too little spare solar power, but the house battery is full enough to help.")]
    [InlineData(4140, 4100, LoadReasonKind.OnGridAllowance, null, "Charging at 4.1 kW The spare solar power is not enough alone, the grid adds the rest that you allow.")]
    [InlineData(4140, 4100, LoadReasonKind.LimitedByCircuit, null, "Charging at 4.1 kW The shared cable has no room for more.")]
    [InlineData(0, 0, LoadReasonKind.WaitingForSurplus, null, "Waits There is not enough spare solar power.")]
    [InlineData(0, 0, LoadReasonKind.StartingSoon, 3, "Waits It starts at 14:06 if the sun stays.")]
    [InlineData(0, 0, LoadReasonKind.StartingSoon, -1, "Waits It starts soon if the sun stays.")]
    [InlineData(0, 0, LoadReasonKind.WaitingAfterStop, 8, "Waits It has just paused and first waits for some minutes. It can start from 14:11 on.")]
    [InlineData(0, 0, LoadReasonKind.SwitchedOff, null, "Not charging It is set to \"Never charge\".")]
    [InlineData(0, 5400, LoadReasonKind.WaitingForSurplus, null, "Pauses now There is not enough spare solar power.")]
    [InlineData(5520, 0, LoadReasonKind.OnSurplus, null, "Not charging The car takes no power yet, or it is full.")]
    [InlineData(5520, 0, LoadReasonKind.DrawsLess, null, "Not charging The car takes less than it could get, for example because it is nearly full.")]
    public async Task WhenAWallboxIsSteered_ThenThePageSaysWhatItReallyDoesAndWhy(
        int requested, int power, LoadReasonKind reason, int? minutesLeft, string expected)
    {
        // Arrange
        await using var host = CreateHost();
        SetLoad(host, LoadControlState.Steering, requested, power);
        host.Load.Mode = reason == LoadReasonKind.SwitchedOff ? FlexibleLoadMode.Off : FlexibleLoadMode.Optimize;
        (host.Load.ControlReason, host.Load.ControlReasonUntil) = (reason, minutesLeft is { } minutes ? host.Time.GetUtcNow().AddMinutes(minutes) : null);

        // Act
        var (page, widget) = (host.RenderPage(), host.RenderWidget());

        // Assert: nothing is only simulated, so nothing "would" happen.
        Assert.StartsWith($"Charger left {expected} ", page.Text("energy-live"), StringComparison.Ordinal);
        Assert.StartsWith($"Charger left {expected} ", widget.Text("energy-live"), StringComparison.Ordinal);
        Assert.DoesNotContain("would", page.Text("energy-section-now"), StringComparison.OrdinalIgnoreCase);
        Assert.Empty(page.FindAllById("energy-decision"));
    }

    [Theory]
    [InlineData(LoadControlState.GivingBack, 11000, "Charging at 11 kW The energy manager gives it back to what you have set. This can take some minutes. It is locked.")]
    [InlineData(LoadControlState.TakingOver, 0, "Not charging The energy manager is about to control it. It is locked.")]
    [InlineData(LoadControlState.KeptOff, 0, "Not charging It is locked.")]
    [InlineData(LoadControlState.NotControlled, 11000, "Charging at 11 kW It is locked.")]
    public async Task WhenAWallboxIsNotSteered_ThenThePageShowsEveryPublishedSentence(LoadControlState state, int power, string expected)
    {
        // Arrange
        await using var host = CreateHost();
        SetLoad(host, state, requested: null, power);
        host.Load.ControlNotices = [new ControlNotice(ControlNoticeKind.Information, "It is locked.")];

        // Act & Assert
        Assert.StartsWith($"Charger left {expected} ", host.RenderPage().Text("energy-live"), StringComparison.Ordinal);
        Assert.StartsWith($"Charger left {expected} ", host.RenderWidget().Text("energy-live"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenAWallboxIsPausedAlthoughItMayCharge_ThenTheCarIsNotSaidToBeFull()
    {
        // Arrange: somebody has paused it shortly after its start.
        await using var host = CreateHost();
        SetLoad(host, LoadControlState.Steering, 5520, 0);
        (host.Load.ControlReason, host.Charger.IsPaused) = (LoadReasonKind.DrawsLess, true);

        // Act & Assert
        Assert.StartsWith("Charger left Paused The wallbox says that it is paused.", host.RenderPage().Text("energy-live"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenAWallboxChargesAtOnce_ThenItIsLeftAloneOnlyForThisCar()
    {
        // Arrange
        await using var host = CreateHost();
        SetLoad(host, LoadControlState.NotControlled, requested: null, 11000);
        host.Load.Mode = FlexibleLoadMode.Normal;

        // Act
        var text = host.RenderPage().Text("energy-live");
        host.Load.ReturnToOptimizeOnUnplug = false;

        // Assert
        Assert.Contains("It is set to \"At once, as today\", so the energy manager leaves it alone.", text, StringComparison.Ordinal);
        Assert.Contains("The next car follows the sun again.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("The next car", host.RenderPage().Text("energy-live"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "Cannot be reached")]
    [InlineData(false, "Really Cannot be reached With the energy manager Would charge at 5.5 kW")]
    public async Task WhenAWallboxCannotBeReached_ThenItsLastValuesAreNotThoseOfNow(bool isControlled, string expected)
    {
        // Arrange: it charged when it was last asked.
        await using var host = isControlled ? CreateHost() : new EnergyPageTestHost(TestResults.Create() with { Sessions = [TestResults.Session(isOpen: true, daysAgo: 0)] });
        host.Decide(LoadReasonKind.OnSurplus, 5520m);
        SetLoad(host, isControlled ? LoadControlState.Steering : LoadControlState.NotControlled, isControlled ? 5520 : null, 5400);
        host.Load.Vehicles = new Dictionary<string, VehicleConfiguration> { ["Small car"] = new() };
        (host.Charger.IsPluggedIn, host.Charger.IsConnected) = (true, false);
        var id = isControlled ? "energy-live" : "energy-decision";

        // Act
        var (page, widget) = (host.RenderPage(), host.RenderWidget());

        // Assert
        Assert.StartsWith($"Charger left {expected}", page.Text(id), StringComparison.Ordinal);
        Assert.StartsWith($"Charger left {expected}", widget.Text(id), StringComparison.Ordinal);
        Assert.DoesNotContain("since", page.Text(id), StringComparison.Ordinal);
        Assert.Empty(page.FindAllById("energy-car"));
        Assert.Empty(widget.FindAllById("energy-decision-car"));
        Assert.Equal(isControlled ? 0 : 1, page.FindAll($"[data-testid={id}] .energy-decision-charging").Count);
    }

    [Fact]
    public async Task WhenAWallboxWasNotReadForALongTime_ThenItCannotBeReached()
    {
        // Arrange: whoever asks it hangs, so nothing says that it is not connected.
        await using var host = CreateHost();
        SetLoad(host, LoadControlState.Steering, 5520, 5400);
        var page = host.RenderPage();
        Assert.StartsWith("Charger left Charging at 5.4 kW", page.Text("energy-live"), StringComparison.Ordinal);

        // Act
        host.Time.Advance(TimeSpan.FromMinutes(20));

        // Assert
        await page.WaitForAssertionAsync(() => Assert.StartsWith("Charger left Cannot be reached", page.Text("energy-live"), StringComparison.Ordinal), TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenNoCarIsPluggedIn_ThenThisIsAllThatIsSaid()
    {
        // Arrange
        await using var host = CreateHost();
        SetLoad(host, LoadControlState.NotControlled, requested: null, 0);
        host.Charger.IsPluggedIn = false;

        // Act & Assert
        Assert.StartsWith("Charger left No car is plugged in With the sun", host.RenderPage().Text("energy-live"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheOwnerShouldLookAtIt_ThenItHasItsOwnLineWithTheTechnicalPart()
    {
        // Arrange
        await using var host = CreateHost();
        SetLoad(host, LoadControlState.Steering, 4140, 4100);
        host.Load.ControlReason = LoadReasonKind.OnSurplus;
        host.Load.ControlNotices = [new ControlNotice(ControlNoticeKind.Warning, "Something is wrong.", "Technical.")];

        // Act
        var page = host.RenderPage();

        // Assert
        Assert.StartsWith($"Charger left Charging at 4.1 kW {Sun} Something is wrong. Details Technical. With", page.Text("energy-live"), StringComparison.Ordinal);
        Assert.Equal("Something is wrong. Details Technical.", page.Text("energy-live-note"));
    }

    [Fact]
    public async Task WhenTheOwnerChoosesHowAWallboxCharges_ThenItIsSavedAndNeverSaysWhatItMeans()
    {
        // Arrange
        await using var host = CreateHost();
        SetLoad(host, LoadControlState.Steering, 0, 0);
        var page = host.RenderPage();
        var choices = page.FindAll("[data-testid=energy-mode] option").Select(option => option.Text()).ToArray();

        // Act
        await page.Find("[data-testid=energy-mode]").ChangeAsync(nameof(FlexibleLoadMode.Off));

        // Assert
        Assert.Equal(["With the sun", "At once, as today", "Never charge"], choices);
        Assert.Equal((FlexibleLoadMode.Off, 1), (host.Load.Mode, host.Storage.SaveCount));
        Assert.Contains("Also when you go back to the simulation.", page.Text("energy-live"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenThereAreNoResultsYet_ThenThePageStillShowsWhatIsControlled()
    {
        // Arrange: for example right after the setup.
        await using var host = CreateHost();
        host.Manager.Comparison = null;
        SetLoad(host, LoadControlState.Steering, 5520, 5400);

        // Act & Assert
        Assert.StartsWith("Charger left Charging at 5.4 kW", host.RenderPage().Text("energy-live"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenNothingIsControlled_ThenHowAWallboxChargesIsOnlyInTheSettings()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());

        // Act
        var (page, widget) = (host.RenderPage(), host.RenderWidget());

        // Assert
        Assert.Empty(page.FindAllById("energy-mode"));
        Assert.Empty(widget.FindAllById("energy-mode"));
        Assert.Single(page.FindAllById("energy-decision"));
    }

    [Theory]
    [InlineData(LoadControlState.KeptOff)]
    [InlineData(LoadControlState.GivingBack)]
    public async Task WhenTheControlIsOffButSomethingIsLeftOfIt_ThenThePageStillShowsIt(LoadControlState state)
    {
        // Arrange
        await using var host = CreateHost();
        host.Manager.IsEnabled = false;
        SetLoad(host, state, requested: null, 0);

        // Act & Assert
        Assert.Single(host.RenderPage().FindAllById("energy-live"));
    }

    [Fact]
    public async Task WhenThePowerOfAWallboxChanges_ThenThePageFollows()
    {
        // Arrange
        await using var host = CreateHost();
        SetLoad(host, LoadControlState.Steering, 5520, 5400);
        host.Load.ControlReason = LoadReasonKind.OnSurplus;
        var page = host.RenderPage();

        // Act
        host.Charger.ChargingPower = 4200m;

        // Assert
        await page.WaitForAssertionAsync(() => Assert.Contains("Charging at 4.2 kW", page.Text("energy-live"), StringComparison.Ordinal), TestTimeouts.Default);
    }

    private static EnergyPageTestHost CreateHost()
    {
        var host = new EnergyPageTestHost(TestResults.Create(batteryChangeWith: 0m));
        (host.Manager.Mode, host.Manager.IsEnabled, host.Manager.Control) = (EnergyManagerMode.Active, true, ControlState.Active);
        (host.Charger.IsPluggedIn, host.Charger.ControlStatus) = (true, HomeBlaze.Abstractions.Devices.Energy.VehicleChargerControlStatus.Available);
        return host;
    }

    private static void SetLoad(EnergyPageTestHost host, LoadControlState state, int? requested, int power) =>
        (host.Load.Control, host.Load.RequestedPower, host.Charger.ChargingPower) = (state, requested, power);
}
