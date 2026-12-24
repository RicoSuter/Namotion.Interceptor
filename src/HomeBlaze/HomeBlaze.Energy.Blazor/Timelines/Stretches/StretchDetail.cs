namespace HomeBlaze.Energy.Blazor.Timelines.Stretches;

/// <summary>
/// How fine the stretches of a day are, so that neither small steps nor short pauses hide what happened.
/// </summary>
/// <param name="MinimumDuration">Charging with another reason or power that lasts shorter belongs to the charging before or after it.</param>
/// <param name="MaximumPause">A charging goes on after a shorter pause.</param>
internal sealed record StretchDetail(TimeSpan MinimumDuration, TimeSpan MaximumPause)
{
    /// <summary>For the details of a block, which name every pause that is not only a moment.</summary>
    public static StretchDetail Parts { get; } = new(TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(3));

    /// <summary>For a drawing, in which a shorter stretch has no room for its text.</summary>
    public static StretchDetail Timeline { get; } = new(TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(30));
}
