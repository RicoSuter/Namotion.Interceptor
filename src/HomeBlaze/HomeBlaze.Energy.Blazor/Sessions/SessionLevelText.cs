using HomeBlaze.Energy.Blazor.Texts;
using HomeBlaze.Energy.Results;

namespace HomeBlaze.Energy.Blazor.Sessions;

/// <summary>Says which levels the car of a session had, as far as they are known.</summary>
internal static class SessionLevelText
{
    /// <summary>
    /// The car with the levels that it really came and left with, such as "Small car, 20% to about 64%", or null when nothing is known about it. The second one
    /// is calculated from the energy.
    /// </summary>
    public static string? DescribeCar(SessionResult session)
    {
        if (session is not { Vehicle: { Name: { } name, LevelAtPlugIn: { } level }, Real.Level: { } realLevel })
        {
            return session.Vehicle?.Name;
        }

        var (first, last) = (EnergyFormat.Percent(level), EnergyFormat.Percent(realLevel));
        return first == last ? $"{name}, {first}" : $"{name}, {first} to about {last}";
    }

    /// <summary>The level with the energy manager as the end of a sentence, or null when it is not known or the same as the real one.</summary>
    public static string? DescribeOtherLevel(SessionResult session)
    {
        if (session is not { WithManager.Level: { } level, Real.Level: { } realLevel } || EnergyFormat.Percent(level) == EnergyFormat.Percent(realLevel))
        {
            return null;
        }

        return session.IsPreliminary ? $", at about {EnergyFormat.Percent(level)} now" : $", at about {EnergyFormat.Percent(level)}";
    }

    /// <summary>That the car left or would have left with less than it should always have, or null when it did not.</summary>
    public static string? DescribeBelowMinimum(SessionResult session, bool isControlled)
    {
        var isBelow = isControlled ? session.UnpluggedAt is not null && WasReallyBelowMinimum(session) : session.IsBelowMinimumLevel;
        if (!isBelow || session.Vehicle?.MinimumLevel is not { } minimum)
        {
            return null;
        }

        var target = $"left below the {EnergyFormat.Percent(minimum)} that it should always have";
        if (isControlled)
        {
            return $"It {target}";
        }

        return WasReallyBelowMinimum(session) ? $"It also really {target}" : $"Would have {target}";
    }

    /// <summary>Whether the car really left below its minimum level as well, so that the energy manager had not more to give.</summary>
    public static bool WasReallyBelowMinimum(SessionResult session) => session.Real.Level < session.Vehicle?.MinimumLevel;
}
