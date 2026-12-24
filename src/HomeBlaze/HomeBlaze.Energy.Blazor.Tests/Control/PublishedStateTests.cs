using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Energy.Blazor.Control;
using HomeBlaze.Energy.Blazor.Control.Live;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Control;
using HomeBlaze.Energy.Control.Notices;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing.Control;
using HomeBlaze.Energy.Tests.Testing.Graph;

namespace HomeBlaze.Energy.Blazor.Tests.Control;

/// <summary>
/// Compares what the page says with what is really true, for every state as the real control publishes it in a closed loop with a wallbox behind a cloud.
/// Nothing is set by hand but what the owner and his devices do.
/// </summary>
public sealed class PublishedStateTests : IDisposable
{
    private const string Nothing = "nothing is controlled";

    private FileStream? _lockedFile;

    /// <summary>The state, what must be in the label, in the line of the wallbox and in the alerts at the top, which are empty when nothing is given.</summary>
    public static TheoryData<string, string, string, string> States => new()
    {
        { "charges with the sun", "Controls your wallbox", "Charging at 5.5 kW: There is enough spare solar power.", "" },
        { "waits for the sun", "Controls your wallbox", "Waits: There is not enough spare solar power.", "" },
        { "is about to start", "Controls your wallbox", "It starts slowly as soon as the wallbox has shown its new limit twice.", "" },
        { "just plugged in", "Controls your wallbox", "Charging at 11 kW: The energy manager is about to control it.", "" },
        { "did not start", "Controls your wallbox", "Not charging: The car did not start again after a pause.", "" },
        { "paused by its owner", "Controls your wallbox", "Paused: Somebody else has paused it.", "" },
        { "just paused by its owner", "Controls your wallbox", "Paused: The wallbox says that it is paused.", "" },
        { "limit changed and the car stops", "Controls your wallbox", "Not charging: The car takes no power yet, or it is full. Somebody else has changed its limit to 4.8 kW.", "" },
        { "a command fails and the car stops", "Controls your wallbox", "Not charging: The car takes no power yet, or it is full. Something is wrong with the commands to it.", "" },
        { "waits for the installation", "Controls your wallbox", "The car waits because the installation has no power left for it.", "" },
        { "offline while it is steered", "Controls your wallbox", "Cannot be reached: ", "" },
        { "without internet while it is steered", "Controls your wallbox", "Cannot be reached: It goes on with what it was told last", "" },
        { "without internet while it is paused", "Controls your wallbox", "Cannot be reached: It goes on with what it was told last", "" },
        { "gone while it is paused", "Starts to control", "If the car there was paused, it stays paused until then.", "Waiting for Car." },
        { "refuses commands", "Controls your wallbox", "The wallbox did not take several commands", "" },
        { "cannot be saved", "Controls your wallbox", "The energy manager cannot save what it needs to give it back", "" },
        { "set to charge at once", "Controls your wallbox", "It is set to \"At once, as today\", so the energy manager leaves it alone.", "" },
        { "without the meter", "On, but the spare solar power is not known", "The spare solar power is not known, so it may charge at once.", "Grid meter 1 is offline." },
        { "with a wrong setting", "On, but cannot control", "Charging at 11 kW: ", "because a setting is wrong. Until you have corrected it, your car usually charges as without it, also from the grid." },
        { "locked", "Controls your wallbox", "The wallbox is locked.", "" },
        { "another wallbox is at its place", "Controls your wallbox", "", "The wallbox with the serial number 123 cannot be found. It was left as it was, so it may still be paused." },
        { "switched off a moment ago", "Gives your wallbox back", "Waits: ", "" },
        { "switched off and offline", "Gives your wallbox back", "Cannot be reached: ", "" },
        { "given back", "Simulation, nothing is controlled", "The energy manager does not control it now.", "" },
        { "never charges without control", "Simulation, but Car stays paused", "It is set to \"Never charge\".", "" },
        { "never charges but its owner has resumed it", "Simulation, but Car", "Charging at 4.1 kW: It is set to \"Never charge\".", "" },
        { "never charges but was locked before it could be paused", "Simulation, but Car", "It is set to \"Never charge\".", "" },
        { "files cannot be read without control", "Simulation, but", "Paused: ", "cannot read or save what it needs to give your wallbox back" }
    };

    [Theory]
    [MemberData(nameof(States))]
    public async Task WhenTheControlHasPublishedAState_ThenLabelLineAndAlertsAreTrue(string state, string label, string line, string alert)
    {
        // Arrange
        await using var house = await ReachAsync(state);
        house.Manager.Status = ServiceStatus.Running;

        // Act
        var page = Read(house);

        // Assert: what is written for this state.
        Assert.Contains(label, page.Label, StringComparison.Ordinal);
        Assert.Contains(line, page.Line, StringComparison.Ordinal);
        Assert.Contains(alert, page.Alerts, StringComparison.Ordinal);
        Assert.Equal(alert.Length == 0, page.Alerts.Length == 0);

        // Assert: what must hold in all of them.
        var situation = house.Charger.Situation;
        var isHeld = house.Commands.Count > 0 && (situation.IsPaused || situation.Current != 16) && state != "paused by its owner";
        Assert.False(isHeld && page.Label.Contains(Nothing, StringComparison.Ordinal), $"{page} {situation}");
        if (situation.Power > 0m)
        {
            Assert.DoesNotContain("paused", page.Label, StringComparison.OrdinalIgnoreCase);
            Assert.False(page.Line.StartsWith("Waits", StringComparison.Ordinal) || page.Line.StartsWith("Paused", StringComparison.Ordinal), $"{page} {situation}");
        }
        else
        {
            Assert.DoesNotContain("Charging at", page.Line, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("somebody else has started", page.Line, StringComparison.OrdinalIgnoreCase);
    }

    private static (string Label, string Line, string Alerts) Read(ControlledHouse house)
    {
        using var culture = new CultureScope("en-US");
        var (manager, resolver) = (house.Manager, house.Manager.PathResolver);
        var live = LiveLoad.Create(house.Load, LiveDevice.Read(manager, house.Load, resolver, house.Now), house.Now, time => $"{time:HH:mm}", hasBattery: false, isActive: manager.Control == ControlState.Active);
        var line = $"{live.Headline}: {string.Join(' ', house.Load.ControlNotices.Select(notice => notice.Text).Prepend(live.Reason)).TrimStart()}";
        return (ControlSummary.Create(manager, resolver, house.Now).Text, line, string.Join(' ', ControlAlerts.Find(manager, resolver).Select(notice => notice.Text)));
    }

    public void Dispose() => _lockedFile?.Dispose();

    private async Task<ControlledHouse> ReachAsync(string state)
    {
        var house = new ControlledHouse();
        await (state switch
        {
            "charges with the sun" => ChargeAsync(house),
            "waits for the sun" => WaitAsync(house),
            "is about to start" => StartAsync(house),
            "paused by its owner" => ChangeAsync(house, situation => situation with { IsPaused = true }, () => house.Load.Control == LoadControlState.LeftToOwner),
            "waits for the installation" => ChangeAsync(house, situation => situation with { WantsPower = false, IsWaitingForPower = true }),
            "offline while it is steered" => ChangeAsync(house, situation => situation with { IsOffline = true }),
            "without internet while it is steered" => LoseInternetAsync(house, ChargeAsync),
            "without internet while it is paused" => LoseInternetAsync(house, WaitAsync),
            "locked" => ChangeAsync(house, situation => situation with { Status = VehicleChargerControlStatus.Locked }),
            "another wallbox is at its place" => ReplaceAsync(house),
            "refuses commands" => RefuseAsync(house),
            "cannot be saved" => FillDiskAsync(house),
            "set to charge at once" => ChooseAsync(house, FlexibleLoadMode.Normal),
            "with a wrong setting" => BreakAsync(house),
            "without the meter" => LoseMeterAsync(house),
            "switched off a moment ago" => SwitchOffAsync(house, minutes: 0),
            "switched off and offline" => SwitchOffAsync(house, minutes: 5, isOffline: true),
            "given back" => SwitchOffAsync(house, minutes: 20),
            "never charges without control" => NeverChargeAsync(house),
            "never charges but its owner has resumed it" => ResumeAsync(house),
            "never charges but was locked before it could be paused" => LockAsync(house),
            "files cannot be read without control" => LockFilesAsync(house),
            "limit changed and the car stops" => LimitAsync(house),
            "a command fails and the car stops" => FailAsync(house),
            "did not start" => StayAsleepAsync(house),
            "just paused by its owner" => ChangeAsync(house, situation => situation with { IsPaused = true }, () => house.Charger.IsPaused == true && house.Load.RequestedPower is null),
            "just plugged in" => PlugInAsync(house),
            "gone while it is paused" => DisappearAsync(house),
            _ => throw new ArgumentOutOfRangeException(nameof(state), state, "This state is not known.")
        });
        return house;
    }

    private static async Task ChargeAsync(ControlledHouse house)
    {
        house.Production = 6000m;
        await house.RunUntilAsync(() => house.Charger.Situation is { Current: 8, IsPaused: false });
        await house.RunAsync(15);
    }

    private static async Task WaitAsync(ControlledHouse house)
    {
        await house.RunUntilAsync(() => house.Charger.Situation.IsPaused);
        await house.RunAsync(10);
    }

    // The wallbox then still shows what it has reported last.
    private static async Task LoseInternetAsync(ControlledHouse house, Func<ControlledHouse, Task> reachAsync)
    {
        await reachAsync(house);
        house.Charger.IsReachable = false;
        await house.RunAsync(10);
    }

    private static async Task StartAsync(ControlledHouse house)
    {
        await WaitAsync(house);
        house.Charger.Situation = house.Charger.Situation with { Current = 13 };
        house.Production = 8000m;
        await house.RunUntilAsync(() => house.Load.RequestedPower > 0m);
    }

    private static async Task ChangeAsync(ControlledHouse house, Func<ChargerSituation, ChargerSituation> change, Func<bool>? isReached = null)
    {
        await ChargeAsync(house);
        house.Charger.Situation = change(house.Charger.Situation);
        if (isReached is not null)
        {
            await house.RunUntilAsync(isReached);
        }
        else
        {
            await house.RunAsync(2.5);
        }
    }

    private static async Task LimitAsync(ControlledHouse house)
    {
        await ChargeAsync(house);
        house.Charger.Situation = house.Charger.Situation with { Current = 7, WantsPower = false };
        house.Charger.Poll();
        await house.RunUntilAsync(() => house.Load.ControlNotices.Length > 0);
    }

    private static async Task FailAsync(ControlledHouse house)
    {
        await ChargeAsync(house);
        house.Charger.Respond = _ => CommandResult.Failed;
        house.Charger.Situation = house.Charger.Situation with { WantsPower = false };
        house.Production = 9000m;
        await house.RunUntilAsync(() => house.Load.ControlNotices.Any(notice => notice.Kind == ControlNoticeKind.Warning));
        await house.RunAsync(1.5);
    }

    private static async Task StayAsleepAsync(ControlledHouse house)
    {
        await WaitAsync(house);
        house.Charger.Situation = house.Charger.Situation with { WantsPower = false };
        house.Production = 8000m;
        await house.RunUntilAsync(() => house.Events.Any(entry => entry.Kind == ControlEventKind.DidNotStart));
        await house.RunAsync(5);
    }

    private static async Task PlugInAsync(ControlledHouse house)
    {
        house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = false };
        await house.RunAsync(10);
        house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = true };
        house.Charger.Poll();
    }

    private static async Task DisappearAsync(ControlledHouse house)
    {
        await WaitAsync(house);
        house.Remove("Car");
        await house.RunAsync(5);
    }

    private static async Task ReplaceAsync(ControlledHouse house)
    {
        house.Charger.SerialNumber = "123";
        await WaitAsync(house);
        house.Charger.Replace("456");
        await house.RunAsync(5);
    }

    private static async Task RefuseAsync(ControlledHouse house)
    {
        house.Charger.Respond = command => command == "16 A" ? CommandResult.Accepted : CommandResult.Failed;
        house.Production = 5000m;
        await house.RunUntilAsync(() => house.Load.Control == LoadControlState.Refused);
        await house.RunAsync(5);
    }

    private static async Task FillDiskAsync(ControlledHouse house)
    {
        house.CanSave = false;
        await house.RunAsync(5);
    }

    private static async Task ChooseAsync(ControlledHouse house, FlexibleLoadMode mode)
    {
        await ChargeAsync(house);
        house.Load.Mode = mode;
        await house.RunAsync(15);
    }

    private static async Task BreakAsync(ControlledHouse house)
    {
        await ChargeAsync(house);
        house.Load.Allowance = -1m;
        await house.RunAsync(15);
    }

    private static async Task LoseMeterAsync(ControlledHouse house)
    {
        await ChargeAsync(house);
        house.IsGridReachable = false;
        await house.RunUntilAsync(() => house.Manager.Control == ControlState.DataMissing);
        await house.RunAsync(10);
    }

    private static async Task SwitchOffAsync(ControlledHouse house, double minutes, bool isOffline = false)
    {
        await WaitAsync(house);
        house.Charger.Situation = house.Charger.Situation with { IsOffline = isOffline };
        house.Manager.IsEnabled = false;
        await house.RunAsync(minutes);
    }

    private static async Task NeverChargeAsync(ControlledHouse house)
    {
        await WaitAsync(house);
        house.Load.Mode = FlexibleLoadMode.Off;
        await house.RunAsync(2);
        house.Manager.IsEnabled = false;
        await house.RunAsync(10);
    }

    private static async Task ResumeAsync(ControlledHouse house)
    {
        await NeverChargeAsync(house);
        house.Charger.Situation = house.Charger.Situation with { IsPaused = false };
        await house.RunAsync(10);
    }

    private static async Task LockAsync(ControlledHouse house)
    {
        await ChargeAsync(house);
        house.Load.Mode = FlexibleLoadMode.Off;
        house.Charger.Situation = house.Charger.Situation with { Status = VehicleChargerControlStatus.Locked };
        house.Charger.Poll();
        await house.RunAsync(5);
        house.Manager.IsEnabled = false;
        await house.RunAsync(5);
    }

    private async Task LockFilesAsync(ControlledHouse house)
    {
        await WaitAsync(house);
        house.IsRunning = false;
        house.Manager.IsEnabled = false;
        _lockedFile = new FileStream(house.Data.GetDeviceFiles().Single(), FileMode.Open, FileAccess.Read, FileShare.None);
        house.Start();
        await house.RunAsync(5);
    }
}
