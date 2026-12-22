namespace HomeBlaze.Host.Services.Navigation;

/// <summary>
/// Options of <see cref="NavigationTreeService"/>, read once when the service is created.
/// </summary>
/// <remarks>
/// The first change after a quiet period builds the tree right away. Changes that come while a build is pending or
/// within the gap after a build are built together once the graph is quiet for <see cref="Debounce"/>, at most
/// <see cref="MaximumDelay"/> after the first of them, and not before the gap after the end of the last build: the
/// longer of <see cref="MinimumGap"/> and 20 times the duration of that build, so that builds take at most about 5% of
/// one core. The gap wins over <see cref="MaximumDelay"/>. A build that throws is retried after the longer of the gap
/// and <see cref="Debounce"/>, which doubles with each further consecutive failure up to 30 seconds.
/// </remarks>
public sealed class NavigationTreeOptions
{
    /// <summary>
    /// Gets or sets how long the graph must be quiet before changes that came within the gap after a build are built.
    /// Greater than zero and at most one minute.
    /// </summary>
    public TimeSpan Debounce { get; set; } = TimeSpan.FromMilliseconds(50);

    /// <summary>
    /// Gets or sets the shortest gap from the end of a build to the start of the next one. Zero to one minute.
    /// </summary>
    public TimeSpan MinimumGap { get; set; } = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Gets or sets the longest time from the first change of a batch to the build that shows it, while the graph keeps
    /// changing within <see cref="Debounce"/>. Zero to ten minutes.
    /// </summary>
    public TimeSpan MaximumDelay { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Gets or sets how often a build that overlapped a structure change of the graph runs, before the last one is
    /// published anyway and another build is scheduled.
    /// </summary>
    public int MaximumAttempts { get; set; } = 3;
}
