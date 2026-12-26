using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Virtual.Model;

/// <summary>A URL that an HTTP subject reads JSON from, and how often.</summary>
public sealed record HttpSource
{
    /// <summary>The time between two reads when <see cref="Interval"/> is null: one minute.</summary>
    public static TimeSpan DefaultInterval { get; } = TimeSpan.FromMinutes(1);

    /// <summary>The absolute http or https URL, without credentials; it can hold a secret, so messages never show it.</summary>
    [Configuration]
    public string? Url { get; init; }

    /// <summary>The time between two reads, from one second to 30 days; the default is <see cref="DefaultInterval"/> when null.</summary>
    [Configuration]
    public TimeSpan? Interval { get; init; }
}
