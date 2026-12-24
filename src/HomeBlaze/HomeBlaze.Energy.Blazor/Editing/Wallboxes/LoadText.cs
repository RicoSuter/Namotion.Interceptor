using HomeBlaze.Energy.Blazor.Editing.Devices;
using HomeBlaze.Energy.Blazor.Editing.Drafts;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Blazor.Editing.Wallboxes;

/// <summary>Names wallboxes and what they do.</summary>
internal static class LoadText
{
    public static string GetMode(FlexibleLoadMode mode) => mode switch
    {
        FlexibleLoadMode.Optimize => "With the sun",
        FlexibleLoadMode.Normal => "At once, as today",
        FlexibleLoadMode.Off => "Never charge",
        FlexibleLoadMode.Fast => "Full power, the same as at once",
        _ => "Not known"
    };

    /// <summary>What a wallbox can do while the spare solar power is not known.</summary>
    public static readonly (WhenDataMissing, string)[] WithoutData =
        [(WhenDataMissing.Normal, "Charge at once, as today"), (WhenDataMissing.Minimum, "Charge slowly"), (WhenDataMissing.Off, "Wait until the values are back")];

    /// <summary>What can happen after somebody else has paused a wallbox.</summary>
    public static readonly (ExternalChange, string)[] AfterPause =
    [
        (ExternalChange.RespectUntilNotReady, "Leave it paused for this car"),
        (ExternalChange.RespectUntilModeChanged, "Leave it paused until I change how it charges"),
        (ExternalChange.Override, "Start it again when there is enough sun")
    ];

    /// <summary>The name of the device, or the one in the file while the device is not found.</summary>
    public static string GetName(ChargerLoadDraft load, DeviceValues values)
    {
        if (load.ChargerPath is { Length: > 0 } path && values.FindSubject(path) is not null)
        {
            return values.GetName(DeviceValueKind.Charger, path);
        }

        return string.IsNullOrWhiteSpace(load.Name) ? "Wallbox without a name" : load.Name;
    }

    /// <summary>What each group of wallboxes with the same number gets from the sun. Only those that follow it share it.</summary>
    /// <param name="groups">The groups, the first ones first.</param>
    public static IReadOnlyList<string> GetGroupTitles(IReadOnlyList<IReadOnlyList<ChargerLoadDraft>> groups)
    {
        var following = groups.Where(group => group.Any(FollowsSun)).ToList();
        return [.. groups.Select(group => GetGroupTitle(group, following.IndexOf(group), following.Count))];
    }

    private static string GetGroupTitle(IReadOnlyList<ChargerLoadDraft> group, int index, int followingCount)
    {
        if (index < 0)
        {
            return group.All(load => load.Mode == FlexibleLoadMode.Off) ? "Does not charge" : "Does not wait for the sun";
        }

        var share = group.Count(FollowsSun) > 1 ? "They share the sun evenly" : null;
        if (followingCount == 1)
        {
            return share ?? "Gets all the spare sun";
        }

        var place = index switch
        {
            0 => "Gets the sun first",
            _ when index == followingCount - 1 => "Gets what is left",
            _ => "Comes next"
        };
        return share is null ? place : $"{place}. {share}";
    }

    private static bool FollowsSun(ChargerLoadDraft load) => load.Mode == FlexibleLoadMode.Optimize;
}
