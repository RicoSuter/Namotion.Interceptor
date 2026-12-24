namespace HomeBlaze.Energy.Blazor.Editing.Drafts;

/// <summary>A part of the configuration of an energy manager while it is edited, with an identity that stays when parts around it are added or removed.</summary>
public abstract class DraftItem
{
    private static long _lastNumber;

    private protected DraftItem()
    {
        Id = $"energy-item-{Interlocked.Increment(ref _lastNumber)}";
    }

    /// <summary>Identifies the part on the page.</summary>
    internal string Id { get; }
}
