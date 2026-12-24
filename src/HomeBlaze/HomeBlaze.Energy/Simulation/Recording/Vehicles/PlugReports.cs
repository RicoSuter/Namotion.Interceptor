namespace HomeBlaze.Energy.Simulation.Recording.Vehicles;

/// <summary>
/// Evaluates what a car has recorded about its plug, as the last known state at the end of every step.
/// </summary>
internal static class PlugReports
{
    // A car can report its unplugging before the charger does, and a short wrong report is no unplugging.
    private static readonly TimeSpan MinimumUnpluggedTime = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Whether the states are true in at least half of some steps.
    /// </summary>
    public static bool IsTrueForHalf(bool[] states, int[] steps) => steps.Length > 0 && 2 * steps.Count(index => states[index]) >= steps.Length;

    /// <summary>
    /// The time before a plug in whose steps are needed to see whether the first report of a car belongs to it.
    /// </summary>
    public static TimeSpan LookBack => SessionReader.MinimumUnpluggedTime + MinimumUnpluggedTime;

    /// <summary>
    /// Whether a car begins to report its plug in a step, after it was unplugged for longer than a moment.
    /// </summary>
    public static bool IsBeginning(bool[] states, int index, TimeSpan step) =>
        states[index] && index > 0 && (index - 1 - Array.LastIndexOf(states, true, index - 1)) * step > MinimumUnpluggedTime;

    /// <summary>
    /// Whether a car was unplugged for longer than a moment within some steps.
    /// </summary>
    public static bool HasGap(bool[] states, Range steps, TimeSpan step)
    {
        var lastPluggedIn = steps.Start.Value - 1;
        for (var index = steps.Start.Value; index < steps.End.Value; index++)
        {
            if (states[index])
            {
                lastPluggedIn = index;
            }
            else if ((index - lastPluggedIn) * step > MinimumUnpluggedTime)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether a car was plugged in after the start of a session, and was then unplugged until its end although the session went on.
    /// </summary>
    /// <param name="states">The states.</param>
    /// <param name="session">The steps of the session.</param>
    /// <param name="step">The length of a step.</param>
    public static bool HasLeft(bool[] states, Range session, TimeSpan step)
    {
        var (first, end) = (session.Start.Value, session.End.Value);
        var lastPluggedIn = Array.LastIndexOf(states, true, end - 1, end - first);

        // A state from before the session can be an old one, which a late report from the way home has corrected.
        return lastPluggedIn >= 0
            && (end - 1 - lastPluggedIn) * step > MinimumUnpluggedTime
            && Array.IndexOf(states, false, first, lastPluggedIn - first + 1) >= 0;
    }
}
