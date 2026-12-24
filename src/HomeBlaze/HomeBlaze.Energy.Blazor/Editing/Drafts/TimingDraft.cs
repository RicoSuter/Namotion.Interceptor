using HomeBlaze.Energy.Configuration;

namespace HomeBlaze.Energy.Blazor.Editing.Drafts;

/// <summary>Waiting times while they are edited. One without a value is taken from the energy manager, or has its default there.</summary>
public sealed class TimingDraft : DraftItem
{
    internal TimingDraft(TimingConfiguration? timing)
    {
        StartDelay = timing?.StartDelay;
        StopDelay = timing?.StopDelay;
        MinimumOnTime = timing?.MinimumOnTime;
        MinimumOffTime = timing?.MinimumOffTime;
        ChangeInterval = timing?.ChangeInterval;
    }

    internal TimeSpan? StartDelay { get; set; }

    internal TimeSpan? StopDelay { get; set; }

    internal TimeSpan? MinimumOnTime { get; set; }

    internal TimeSpan? MinimumOffTime { get; set; }

    internal TimeSpan? ChangeInterval { get; set; }

    internal TimingConfiguration ToConfiguration() => new()
    {
        StartDelay = StartDelay,
        StopDelay = StopDelay,
        MinimumOnTime = MinimumOnTime,
        MinimumOffTime = MinimumOffTime,
        ChangeInterval = ChangeInterval
    };
}
