using HomeBlaze.Energy.Blazor.Editing.Drafts.Tariffs;

namespace HomeBlaze.Energy.Blazor.Editing.Prices.Times;

/// <summary>A part of a day with one price.</summary>
/// <param name="From">The time from the start of the day.</param>
/// <param name="To">The time from the start of the day, up to a whole day.</param>
/// <param name="Windows">The times with their own price that apply: none where the normal price does, and several where they overlap by mistake.</param>
/// <param name="ImportPrice">What a kWh costs, or null while it is not entered or not clear.</param>
internal sealed record PriceSpan(TimeSpan From, TimeSpan To, IReadOnlyList<WindowDraft> Windows, decimal? ImportPrice);
