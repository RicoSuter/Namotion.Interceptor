using System.Collections.Immutable;
using HomeBlaze.History.Abstractions;

namespace HomeBlaze.Energy.Simulation.Recording.Steps;

/// <summary>
/// Keeps the values of steps that a later read needs again, because a read starts at the plug in as long as a car is plugged in. Per path and
/// aggregation these are the values of consecutive steps.
/// </summary>
internal sealed class KnownStepValues
{
    private readonly Dictionary<(string Path, string Aggregation), Segment> _segments = [];
    private readonly Dictionary<(string Path, string Aggregation), (DateTimeOffset Step, double Value)?> _lastBefore = [];
    private readonly Dictionary<(string Path, string Aggregation), ImmutableArray<HistoryCoverage>> _recordedTimes = [];
    private DateTimeOffset _start;
    private TimeSpan _step;
    private DateTimeOffset _finalUntil;

    /// <summary>
    /// Starts a read and forgets the values that no read starting here or later needs.
    /// </summary>
    /// <param name="start">Start of the first step.</param>
    /// <param name="step">The length of a step.</param>
    /// <param name="finalUntil">The end of the last step that is kept.</param>
    public void StartRead(DateTimeOffset start, TimeSpan step, DateTimeOffset finalUntil)
    {
        if (step != _step || start < _start)
        {
            _segments.Clear();
            _lastBefore.Clear();
            _recordedTimes.Clear();
        }
        else if (start > _start)
        {
            _lastBefore.Clear();
            foreach (var (key, segment) in _segments)
            {
                var count = (int)Math.Max(0, (start - segment.Start) / step);
                if (count >= segment.Values.Count)
                {
                    _segments.Remove(key);
                }
                else
                {
                    segment.Values.RemoveRange(0, count);
                    _segments[key] = segment with { Start = segment.Start + count * step };
                }
            }
        }

        (_start, _step, _finalUntil) = (start, step, finalUntil);
    }

    /// <summary>
    /// Copies the known values from the first step on.
    /// </summary>
    /// <returns>The number of copied values.</returns>
    public int Copy(string path, string aggregation, DateTimeOffset firstStep, double[] values)
    {
        if (!_segments.TryGetValue((path, aggregation), out var segment) || firstStep < segment.Start || firstStep >= GetEnd(segment))
        {
            return 0;
        }

        var offset = (int)((firstStep - segment.Start) / _step);
        var count = Math.Min(values.Length, segment.Values.Count - offset);
        segment.Values.CopyTo(offset, values, 0, count);
        return count;
    }

    /// <summary>
    /// Adds the final ones of these values when they continue the known ones in one of the two directions, or when none are known.
    /// </summary>
    /// <param name="path">The path of the property.</param>
    /// <param name="aggregation">The aggregation.</param>
    /// <param name="firstStep">Start of the first value.</param>
    /// <param name="values">The values, the known ones among them.</param>
    /// <param name="recordedTime">The time that the stores had recorded when they answered with the values that were not known.</param>
    public void Add(
        string path, string aggregation, DateTimeOffset firstStep, ReadOnlySpan<double> values, IReadOnlyCollection<HistoryCoverage> recordedTime)
    {
        AddRecordedTime((path, aggregation), recordedTime);
        var count = (int)Math.Clamp((_finalUntil - firstStep) / _step, 0, values.Length);
        if (count == 0)
        {
            return;
        }

        values = values[..count];
        var key = (path, aggregation);
        if (!_segments.TryGetValue(key, out var segment))
        {
            _segments[key] = new Segment(firstStep, [.. values]);
            return;
        }

        if (firstStep >= segment.Start && firstStep <= GetEnd(segment))
        {
            var knownCount = (int)((GetEnd(segment) - firstStep) / _step);
            if (knownCount < count)
            {
                segment.Values.AddRange(values[knownCount..]);
            }
        }
        else if (firstStep < segment.Start && firstStep + count * _step >= segment.Start)
        {
            segment.Values.InsertRange(0, values[..(int)((segment.Start - firstStep) / _step)]);
            _segments[key] = segment with { Start = firstStep };
        }
    }

    /// <summary>
    /// Gets how much of a time the stores had recorded when they were asked for it, for the value with the least. Whole steps only.
    /// </summary>
    public TimeSpan GetRecordedTime(DateTimeOffset from, DateTimeOffset to) =>
        _recordedTimes.Values.Select(ranges => HistoryCoverage.CoveredDuration(ranges, new HistoryCoverage(from, to))).DefaultIfEmpty().Min();

    /// <summary>
    /// Gets the last step before the start of the read that has a value, null when there is none.
    /// </summary>
    /// <returns>False when it is not known yet.</returns>
    public bool TryGetLastBefore(string path, string aggregation, out (DateTimeOffset Step, double Value)? last) =>
        _lastBefore.TryGetValue((path, aggregation), out last);

    /// <summary>
    /// Keeps the result of <see cref="TryGetLastBefore"/> as long as reads start at the same time.
    /// </summary>
    public void AddLastBefore(string path, string aggregation, (DateTimeOffset Step, double Value)? last) =>
        _lastBefore[(path, aggregation)] = last;

    // Only of the steps that are kept. The others are asked for again, and then the stores can have recorded less.
    private void AddRecordedTime((string Path, string Aggregation) key, IReadOnlyCollection<HistoryCoverage> ranges) =>
        _recordedTimes[key] = HistoryCoverage.Clip(
            WholeSteps.Within(ranges, _step).Concat(_recordedTimes.GetValueOrDefault(key, [])),
            new HistoryCoverage(DateTimeOffset.MinValue, _finalUntil));

    private DateTimeOffset GetEnd(Segment segment) => segment.Start + segment.Values.Count * _step;

    private readonly record struct Segment(DateTimeOffset Start, List<double> Values);
}
