namespace HomeBlaze.Host.Services.Navigation;

/// <summary>
/// Options of <see cref="NavigationTreeService"/>.
/// </summary>
public sealed class NavigationTreeOptions
{
    /// <summary>
    /// Gets or sets how long the graph must be quiet after a change before the tree is built again.
    /// </summary>
    public TimeSpan Debounce { get; set; } = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Gets or sets the shortest time from the end of a build to the start of the next one. A build that throws is
    /// retried after the longer of this and <see cref="Debounce"/>, which doubles with each further consecutive
    /// failure up to 30 seconds.
    /// </summary>
    public TimeSpan MinimumGap { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Gets or sets the longest time from the first change of a batch to the build that shows it, while the graph keeps
    /// changing within <see cref="Debounce"/>. <see cref="MinimumGap"/> still applies.
    /// </summary>
    public TimeSpan MaximumDelay { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Gets or sets how often a build that overlapped a structure change of the graph runs, before the last one is
    /// published anyway and another build is scheduled.
    /// </summary>
    public int MaximumAttempts { get; set; } = 3;
}
