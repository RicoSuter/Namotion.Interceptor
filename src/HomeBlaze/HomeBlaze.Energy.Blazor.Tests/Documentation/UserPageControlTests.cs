using System.Globalization;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Blazor.Control.Live;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Blazor.Texts;
using HomeBlaze.Energy.Control.Notices;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Blazor.Tests.Documentation;

/// <summary>
/// Compares what the page says while the energy manager controls wallboxes with the lists in the documentation, so that an owner who looks one up finds it
/// word for word.
/// </summary>
public class UserPageControlTests
{
    private static readonly EnergyManager Manager = CreateManager();

    public static TheoryData<LoadReasonKind> Reasons => [.. Enum.GetValues<LoadReasonKind>()];

    /// <summary>Everything that the control publishes, by what it is about.</summary>
    public static TheoryData<string> Sentences =>
    [
        ControlTexts.InvalidConfiguration(Manager), ControlTexts.StorageFailed(Manager), ControlTexts.UnexpectedError(Manager), ControlTexts.LastingError(Manager),
        ControlTexts.UsedByOther("Garage"), ControlTexts.WaitingForOther("Garage"), ControlTexts.WaitingForDevices(["Garage"]), ControlTexts.StillGivingBack,
        ControlTexts.SurplusUnknown(Manager, "Grid meter 1 ('/Grid/Power') is offline.", isLasting: true), ControlTexts.DeviceMissing("123", "/Devices/Wallbox"),
        ControlTexts.CircuitUnprotected("Garage", 22_080m, 13_800m, ControlState.Off), ControlTexts.KeptOff, ControlTexts.Refused, ControlTexts.SavingFailed,
        ControlTexts.CommandFailed, ControlTexts.Unreachable, ControlTexts.StartWaiting, ControlTexts.DidNotStart, ControlTexts.LeftToOwner(new ChargerLoad()),
        ControlTexts.DataMissing(new ChargerLoad(), isPowerUnknown: false), ControlTexts.DataMissing(new ChargerLoad(), isPowerUnknown: true),
        ControlTexts.LimitChanged(new ChargerLoad(), 5_520m), ControlTexts.OtherDevice(Until, TimeProvider.System), ControlTexts.NewDevice("123", Until, TimeProvider.System),
        ControlTexts.SameDevice("Wallbox")
    ];

    private static DateTimeOffset Until => new(new DateTime(2026, 5, 20, 14, 35, 0, DateTimeKind.Local));

    [Theory]
    [MemberData(nameof(Sentences))]
    public void WhenTheControlPublishesASentence_ThenTheUserPageListsIt(string sentence) => AssertListed(sentence);

    [Theory]
    [MemberData(nameof(Reasons))]
    public void WhenAWallboxIsSteered_ThenTheUserPageListsTheReason(LoadReasonKind kind) => AssertListed(ReasonText.DescribeLive(kind, "14:35", hasBattery: true));

    [Theory]
    [InlineData(LoadControlState.TakingOver, FlexibleLoadMode.Optimize, false)]
    [InlineData(LoadControlState.GivingBack, FlexibleLoadMode.Optimize, false)]
    [InlineData(LoadControlState.NotControlled, FlexibleLoadMode.Normal, false)]
    [InlineData(LoadControlState.Steering, FlexibleLoadMode.Optimize, false)]
    [InlineData(LoadControlState.Steering, FlexibleLoadMode.Optimize, true)]
    public void WhenThePageHasItsOwnSentenceForAState_ThenTheUserPageListsIt(LoadControlState state, FlexibleLoadMode mode, bool isPaused)
    {
        // Arrange
        var load = new ChargerLoad { Control = state, Mode = mode, RequestedPower = state == LoadControlState.Steering ? 4140m : null };
        var device = new LiveDevice(IsFound: true, IsPluggedIn: true, Power: 0m) { IsPaused = isPaused };

        // Act & Assert
        AssertListed(LiveLoad.Create(load, device, TestResults.Now, time => $"{time:HH:mm}", hasBattery: true).Reason!);
    }

    [Fact]
    public void WhenAWallboxIsNotFound_ThenTheUserPageListsWhatToDo() => AssertListed(LiveLoad.Create(
        new ChargerLoad(), new LiveDevice(IsFound: false, IsPluggedIn: null, Power: null), TestResults.Now, time => $"{time:HH:mm}", hasBattery: true).Reason!);

    private static EnergyManager CreateManager()
    {
        var installation = new TestInstallation();
        installation.Configure();
        installation.Manager.Loads = new Dictionary<string, FlexibleLoadAdapter> { ["Left"] = new ChargerLoad(), ["Right"] = new ChargerLoad() };
        return installation.Manager;
    }

    // Numbers and times are those of the language of the computer.
    private static void AssertListed(string sentence) =>
        Assert.Contains($"\"{sentence.Replace(Until.ToString("t", CultureInfo.CurrentCulture), "14:35", StringComparison.Ordinal)}\"", UserPage.Read(), StringComparison.Ordinal);
}
