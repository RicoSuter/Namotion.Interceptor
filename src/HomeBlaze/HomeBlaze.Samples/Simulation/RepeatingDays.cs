namespace HomeBlaze.Samples.Simulation;

/// <summary>
/// The simulated days repeat every two weeks, so any two weeks have the same weather and the same habits, whatever the date is.
/// </summary>
internal static class RepeatingDays
{
    /// <summary>The number of days until they repeat.</summary>
    public const int Count = 14;

    /// <summary>The number of minutes of a day.</summary>
    public const int MinutesPerDay = 24 * 60;

    /// <summary>
    /// Gets the index of the minute in the repeating days.
    /// </summary>
    public static int GetMinute(DateTime localTime) =>
        DateOnly.FromDateTime(localTime).DayNumber % Count * MinutesPerDay + localTime.Hour * 60 + localTime.Minute;
}
