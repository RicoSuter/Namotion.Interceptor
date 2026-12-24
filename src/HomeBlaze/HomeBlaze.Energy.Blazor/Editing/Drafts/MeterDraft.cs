using HomeBlaze.Energy.Site;

namespace HomeBlaze.Energy.Blazor.Editing.Drafts;

/// <summary>A meter while it is edited.</summary>
public sealed class MeterDraft : DraftItem
{
    internal MeterDraft()
    {
    }

    internal string? Path { get; set; }

    internal bool IsInverted { get; set; }

    /// <summary>Whether the dialog has chosen the path and the owner has not changed it since.</summary>
    internal bool IsSuggested { get; set; }

    internal static MeterDraft From(PowerMeterReference meter) => new() { Path = meter.Path, IsInverted = meter.IsInverted };

    internal PowerMeterReference ToReference() => new() { Path = Path, IsInverted = IsInverted };
}
