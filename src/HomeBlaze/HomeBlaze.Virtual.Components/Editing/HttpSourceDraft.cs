using HomeBlaze.Virtual.Model;

namespace HomeBlaze.Virtual.Components.Editing;

/// <summary>
/// An editable copy of one source of an HTTP subject. JSON entries refer to it by reference, so that a rename carries them
/// along; a draft that is in no list of sources stands for a name that no source has.
/// </summary>
internal sealed class HttpSourceDraft(string name)
{
    private const decimal MinimumSeconds = long.MinValue / (decimal)TimeSpan.TicksPerSecond;
    private const decimal MaximumSeconds = long.MaxValue / (decimal)TimeSpan.TicksPerSecond;

    public string Name { get; set; } = name;

    public string? Url { get; set; }

    /// <summary>The time between two reads; null for the default.</summary>
    public TimeSpan? Interval { get; set; }

    /// <summary>
    /// <see cref="Interval"/> in seconds, for input. A number beyond the range of <see cref="TimeSpan"/> sets its largest
    /// or smallest value, which the validator reports.
    /// </summary>
    public decimal? IntervalSeconds
    {
        get => Interval is { } interval ? interval.Ticks / (decimal)TimeSpan.TicksPerSecond : null;
        set => Interval = value is { } seconds ? TimeSpan.FromTicks((long)(Math.Clamp(seconds, MinimumSeconds, MaximumSeconds) * TimeSpan.TicksPerSecond)) : null;
    }

    public static HttpSourceDraft From(string name, HttpSource? source) => new(name)
    {
        Url = source?.Url,
        Interval = source?.Interval
    };

    public HttpSource ToSource() => new()
    {
        Url = string.IsNullOrWhiteSpace(Url) ? null : Url.Trim(),
        Interval = Interval
    };
}
