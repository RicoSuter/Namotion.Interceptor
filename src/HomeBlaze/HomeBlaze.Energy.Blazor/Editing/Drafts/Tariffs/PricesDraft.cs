namespace HomeBlaze.Energy.Blazor.Editing.Drafts.Tariffs;

/// <summary>The prices of a part of the year while they are edited.</summary>
public abstract class PricesDraft : DraftItem
{
    private protected PricesDraft()
    {
    }

    /// <summary>Whether the dialog shows the fields and not only one line.</summary>
    internal bool IsOpen { get; set; }

    /// <summary>At every time without a window.</summary>
    internal decimal? ImportPrice { get; set; }

    /// <summary>At every time without a window, and for the windows without one.</summary>
    internal decimal? ExportPrice { get; set; }

    /// <summary>The times of the day with other prices.</summary>
    internal List<WindowDraft> Windows { get; } = [];
}
