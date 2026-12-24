using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Results.Profiles;

namespace HomeBlaze.Energy.Blazor.Timelines.Stretches;

/// <summary>
/// Periods that follow each other without a gap and become one stretch.
/// </summary>
internal sealed class StretchGroup(LoadPeriod period, SessionResult? session, TimelineSource source, StretchKind kind)
{
    private readonly List<LoadPeriod> _periods = [period];

    public SessionResult? Session { get; } = session;

    public TimelineSource Source { get; } = source;

    public StretchKind Kind { get; } = kind;

    public IReadOnlyList<LoadPeriod> Periods => _periods;

    public DateTimeOffset From => _periods[0].From;

    public DateTimeOffset To => _periods[^1].To;

    public TimeSpan Duration => To - From;

    /// <summary>Whether a group of the same car follows without a gap, and both are real or both simulated.</summary>
    public bool IsFollowedBy(StretchGroup next) => next.From == To && ReferenceEquals(next.Session, Session) && next.Source == Source;

    /// <summary>Adds the periods of the next group.</summary>
    public void Append(StretchGroup next) => _periods.AddRange(next._periods);
}
