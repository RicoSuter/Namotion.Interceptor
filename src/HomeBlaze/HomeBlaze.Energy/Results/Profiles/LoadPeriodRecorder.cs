using System.Collections.Immutable;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Results.Accumulation;

namespace HomeBlaze.Energy.Results.Profiles;

/// <summary>
/// Divides the steps of one load on a day into its <see cref="LoadPeriod"/>s.
/// </summary>
internal sealed class LoadPeriodRecorder
{
    private readonly List<LoadPeriod> _finished;
    private LoadPeriodAccumulator? _current;

    public LoadPeriodRecorder()
    {
        _finished = [];
    }

    private LoadPeriodRecorder(LoadPeriodRecorder other)
    {
        _finished = [.. other._finished];
        _current = other._current?.Clone();
    }

    public LoadPeriodRecorder Clone() => new(this);

    /// <summary>
    /// Adds a covered step. One without a car and without charging belongs to no period.
    /// </summary>
    /// <param name="step">The step.</param>
    /// <param name="pluggedInAt">When the car was plugged in, or null without one.</param>
    /// <param name="reason">The reason of the manager, or null in a variant without it.</param>
    /// <param name="isManagerActive">Whether the manager really controls the loads.</param>
    public void AddStep(in LoadStep step, DateTimeOffset? pluggedInAt, LoadReasonKind? reason, bool isManagerActive)
    {
        var belongsToPeriod = pluggedInAt is not null || step.IsCharging;
        if (belongsToPeriod && _current is { } current && current.Contains(step, pluggedInAt, reason, isManagerActive))
        {
            current.Add(step);
            return;
        }

        if (_current is { } finished)
        {
            _finished.Add(finished.CreatePeriod());
        }

        _current = belongsToPeriod ? new LoadPeriodAccumulator(step, pluggedInAt, reason, isManagerActive) : null;
    }

    /// <summary>
    /// Creates the periods until now.
    /// </summary>
    public ImmutableArray<LoadPeriod> CreatePeriods() => _current is { } current ? [.. _finished, current.CreatePeriod()] : [.. _finished];
}
