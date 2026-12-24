using System.Globalization;
using System.Text.RegularExpressions;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Control.Notices;

/// <summary>
/// Says each state of the control once, in the words of the owner. The page shows these sentences as they are, and a message puts the name of the wallbox
/// before them.
/// </summary>
internal static partial class ControlTexts
{
    public const string StillGivingBack =
        "The energy manager still gives back a wallbox that is gone from HomeBlaze or from the settings. This can take some minutes.";

    // True for a car that is paused, and for one that its owner has started again or that was locked before it could be paused.
    public const string KeptOff =
        "It is set to \"Never charge\". Until you choose something else, it keeps what the energy manager has set, also while it is not controlled.";

    public const string Refused =
        "The wallbox did not take several commands, so the energy manager leaves it alone for up to an hour. Until then the car may stay paused. Check it in its app.";

    public const string SavingFailed =
        $"The energy manager cannot save what it needs to give it back, so it leaves it alone. The car {Uncontrolled}. Check whether the disk of the computer is full.";

    public const string CommandFailed = "Something is wrong with the commands to it. The energy manager tries again.";

    public const string Unreachable = "It goes on with what it was told last, so the car may stay paused, or charge without enough solar power.";

    public const string StartWaiting =
        "It starts slowly as soon as the wallbox has shown its new limit twice. Behind a slow cloud this can take up to 6 minutes.";

    public const string DidNotStart =
        "The car did not start again after a pause. It is not paused anymore until it is unplugged. If it needs energy, unplug it and plug it in again.";

    // Usually, because a car that was paused stays so when it cannot be given back.
    private const string Uncontrolled = "usually charges as without it, also from the grid";

    public static string InvalidConfiguration(EnergyManager manager) =>
        $"The energy manager cannot control {GetWallboxes(manager)}, because a setting is wrong. Until you have corrected it, {DescribeUncontrolled(manager)}.";

    public static string StorageFailed(EnergyManager manager) =>
        $"The energy manager cannot read or save what it needs to give {GetWallboxes(manager)} back, so it controls nothing and {DescribeUncontrolled(manager)}. "
        + "Check whether the disk of the computer is full, and whether HomeBlaze may write to its data folder.";

    public static string UnexpectedError(EnergyManager manager) => IsOne(manager)
        ? "Something went wrong. Your wallbox goes on with what it was told last, and is given back when this lasts for some minutes."
        : "Something went wrong. Your wallboxes go on with what they were told last, and are given back when this lasts for some minutes.";

    public static string LastingError(EnergyManager manager) =>
        $"Something went wrong, so the energy manager gives {GetWallboxes(manager)} back. It tries again by itself.";

    public static string UsedByOther(string title) =>
        $"\"{title}\" already controls a wallbox or a meter of this energy manager, and only one of them can. Switch one of them back to simulation.";

    public static string WaitingForOther(string title) => $"\"{title}\" still gives a wallbox back. This energy manager controls it after that.";

    public static string WaitingForDevices(IEnumerable<string> names) => $"Waiting for {string.Join(", ", names)}. HomeBlaze may still be loading it.";

    /// <param name="manager">The manager.</param>
    /// <param name="problem">What is missing, with its addresses.</param>
    /// <param name="isLasting">Whether the loads already do what is set for it.</param>
    public static string SurplusUnknown(EnergyManager manager, string? problem, bool isLasting)
    {
        var text = $"The energy manager does not know how much solar power is left over. {AddressRegex().Replace(problem ?? string.Empty, string.Empty)}".TrimEnd();
        return isLasting ? $"{text} Until this is solved, {DescribeWithoutData(manager)}." : text;
    }

    public static string DeviceMissing(string? serialNumber, string place)
    {
        // Such as "Left" of "/House/Chargers[Left]".
        var wallbox = serialNumber is null ? $"\"{place[(place.LastIndexOfAny(['/', '[']) + 1)..].TrimEnd(']')}\"" : $"with the serial number {serialNumber}";
        return $"The wallbox {wallbox} cannot be found. It was left as it was, so it may still be paused. Check it in its app. It is given back when it is there again.";
    }

    /// <param name="name">The name of the circuit.</param>
    /// <param name="power">What its devices can draw in W.</param>
    /// <param name="maximumPower">What it carries in W.</param>
    /// <param name="state">The state of the control.</param>
    public static string CircuitUnprotected(string name, decimal power, decimal maximumPower, ControlState state)
    {
        var condition = state switch
        {
            ControlState.Off or ControlState.GivingBack => "is off",
            ControlState.Active or ControlState.DataMissing => "cannot control all of it",
            _ => "controls nothing"
        };
        return $"\"{name}\" carries {FormatPower(maximumPower)}, but the wallboxes on it can draw {FormatPower(power)}. Nothing limits them while the energy manager {condition}.";
    }

    public static string LeftToOwner(FlexibleLoadAdapter? load)
    {
        var end = load?.ExternalChange == ExternalChange.RespectUntilModeChanged ? "you change how it charges" : "the car is unplugged";
        return $"Somebody else has paused it. The energy manager leaves it alone until {end}. To let it go on, choose \"At once, as today\" and then \"With the sun\".";
    }

    /// <param name="load">The load.</param>
    /// <param name="isPowerUnknown">Whether its own power is missing, and not the one of the meters.</param>
    public static string DataMissing(FlexibleLoadAdapter load, bool isPowerUnknown)
    {
        var behavior = load.WhenDataMissing switch
        {
            WhenDataMissing.Minimum => "may charge slowly",
            WhenDataMissing.Off => "waits",
            _ => "may charge at once"
        };
        return $"{(isPowerUnknown ? "The wallbox does not report its power" : "The spare solar power is not known")}, so it {behavior}.";
    }

    /// <param name="load">The load.</param>
    /// <param name="power">The new limit in W, or null when it is not known.</param>
    public static string LimitChanged(FlexibleLoadAdapter? load, decimal? power)
    {
        if (load is ChargerLoad { MaximumCurrent: not null })
        {
            return "Somebody else has changed its limit. The energy manager goes on with the one in the settings.";
        }

        var limit = power is null ? null : $" to {FormatPower(power.Value)}";
        return $"Somebody else has changed its limit{limit}. The energy manager does not go above it.";
    }

    public static string OtherDevice(DateTimeOffset until, TimeProvider timeProvider) =>
        $"Another wallbox has answered at its place. {DescribeStart(until, timeProvider)}";

    public static string NewDevice(string? missingSerialNumber, DateTimeOffset until, TimeProvider timeProvider) => missingSerialNumber is null
        ? $"This wallbox is new. {DescribeStart(until, timeProvider)}"
        : $"This wallbox is new, and the one with the serial number {missingSerialNumber} cannot be found. If its number is mistyped, correct it. {DescribeStart(until, timeProvider)}";

    public static string SameDevice(string name) => $"\"{name}\" is the same wallbox, with the same serial number. Only one of them can control it.";

    private static string DescribeStart(DateTimeOffset until, TimeProvider timeProvider) =>
        $"The energy manager controls it from {TimeZoneInfo.ConvertTime(until, timeProvider.LocalTimeZone).ToString("HH:mm", CultureInfo.InvariantCulture)} on.";

    private static string DescribeWithoutData(EnergyManager manager)
    {
        var names = LoadNames.Get(manager);
        var behaviors = manager.Loads
            .Where(load => load.Value is { Mode: FlexibleLoadMode.Optimize })
            .GroupBy(load => load.Value.WhenDataMissing, load => names[load.Key])
            .Select(group => (Names: string.Join(" and ", group), Text: group.Key switch
            {
                WhenDataMissing.Minimum => "charge slowly",
                WhenDataMissing.Off => "do not charge",
                _ => "charge at once, also from the grid"
            }))
            .ToArray();
        return behaviors switch
        {
            [] => "nothing changes at your wallboxes",
            [var all] => $"your cars {all.Text}",
            _ => string.Join(", ", behaviors.Select(behavior => $"cars at {behavior.Names} {behavior.Text}"))
        };
    }

    private static string DescribeUncontrolled(EnergyManager manager) =>
        $"your {(IsOne(manager) ? $"car {Uncontrolled}" : "cars usually charge as without it, also from the grid")}";

    private static bool IsOne(EnergyManager manager) => manager.Loads.Count == 1;

    private static string GetWallboxes(EnergyManager manager) => IsOne(manager) ? "your wallbox" : "your wallboxes";

    private static string FormatPower(decimal power) => string.Create(CultureInfo.CurrentCulture, $"{power / 1000m:0.#} kW");

    [GeneratedRegex(@" \('[^']*'\)")]
    private static partial Regex AddressRegex();
}
