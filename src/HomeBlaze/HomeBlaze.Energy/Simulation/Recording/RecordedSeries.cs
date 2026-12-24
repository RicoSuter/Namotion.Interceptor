using System.Globalization;
using HomeBlaze.Energy.Simulation.Recording.Sources;
using HomeBlaze.Energy.Simulation.Recording.Steps;
using HomeBlaze.History;
using HomeBlaze.History.Abstractions;

namespace HomeBlaze.Energy.Simulation.Recording;

/// <summary>
/// Reads recorded properties as one value per step of a time range, <see cref="double.NaN"/> where the history knows no value.
/// </summary>
/// <param name="stores">The history stores.</param>
/// <param name="start">Start of the first step.</param>
/// <param name="step">The length of a step.</param>
/// <param name="count">The number of steps.</param>
/// <param name="knownValues">The values that earlier reads of the same house have queried.</param>
internal sealed class RecordedSeries(
    IReadOnlyCollection<IHistoryStore> stores, DateTimeOffset start, TimeSpan step, int count, KnownStepValues knownValues)
{
    private const int MaximumPoints = 10_000;
    private static readonly TimeSpan MaximumChunk = TimeSpan.FromDays(1);

    /// <summary>
    /// Start of the first step.
    /// </summary>
    public DateTimeOffset Start { get; } = start;

    /// <summary>
    /// The length of a step.
    /// </summary>
    public TimeSpan Step { get; } = step;

    /// <summary>
    /// The highest number of steps of one query.
    /// </summary>
    public int MaximumChunkLength { get; } = (int)Math.Clamp(MaximumChunk / step, 1, MaximumPoints);

    /// <summary>
    /// Reads the sum of the average powers in W. A step for which one of them is missing has no value.
    /// </summary>
    /// <param name="powers">The powers.</param>
    /// <param name="missingValues">Gets the missing steps of each power.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async Task<double[]> ReadSumAsync(
        IEnumerable<RecordedPower> powers, MissingValues missingValues, CancellationToken cancellationToken)
    {
        var sum = new double[count];
        foreach (var power in powers)
        {
            var values = await ReadAverageAsync(power.Path, cancellationToken).ConfigureAwait(false);
            missingValues.Add(power.Path, values);
            for (var index = 0; index < sum.Length; index++)
            {
                sum[index] += power.IsInverted ? -values[index] : values[index];
            }
        }

        return sum;
    }

    /// <summary>
    /// Reads the time-weighted averages.
    /// </summary>
    public Task<double[]> ReadAverageAsync(string path, CancellationToken cancellationToken) =>
        ReadAverageAsync(path, Start, count, cancellationToken);

    /// <summary>
    /// Reads the time-weighted averages of other steps than the ones of the range.
    /// </summary>
    public Task<double[]> ReadAverageAsync(string path, DateTimeOffset firstStep, int stepCount, CancellationToken cancellationToken) =>
        ReadAsync(path, HistoryAggregations.TimeWeightedAverage, firstStep, stepCount, GetNumber, cancellationToken);

    /// <summary>
    /// Reads the values at the end of every step.
    /// </summary>
    public Task<double[]> ReadLastAsync(string path, CancellationToken cancellationToken) =>
        ReadAsync(path, HistoryAggregations.Last, Start, count, GetNumber, cancellationToken);

    /// <summary>
    /// Reads the numbers of the values of an enum at the end of every step, which are recorded by their names.
    /// </summary>
    public Task<double[]> ReadLastNameAsync<T>(string path, CancellationToken cancellationToken)
        where T : struct, Enum =>
        ReadAsync(path, HistoryAggregations.Last, Start, count, GetEnumNumber<T>, cancellationToken);

    /// <summary>
    /// Reads a recorded bool at the end of every step. A step without a known value has the last known one, also from before the first
    /// step, and false when there is none.
    /// </summary>
    /// <returns>The states, and how many of the first steps have no known value also from before.</returns>
    public async Task<(bool[] States, int UnknownCount)> ReadLastKnownStateAsync(string path, CancellationToken cancellationToken)
    {
        var values = await ReadLastAsync(path, cancellationToken).ConfigureAwait(false);
        var last = double.IsNaN(values[0])
            ? await FindLastKnownBeforeAsync(path, HistoryAggregations.Last, cancellationToken).ConfigureAwait(false)
            : null;
        var state = last is { Value: not 0d };
        var firstKnown = last is null ? Array.FindIndex(values, value => !double.IsNaN(value)) : 0;

        var states = new bool[count];
        for (var index = 0; index < count; index++)
        {
            state = double.IsNaN(values[index]) ? state : values[index] != 0d;
            states[index] = state;
        }

        return (states, firstKnown < 0 ? count : firstKnown);
    }

    /// <summary>
    /// Finds the last step before the range that has a value, null when there is none.
    /// </summary>
    public async Task<(DateTimeOffset Step, double Value)?> FindLastKnownBeforeAsync(
        string path, string aggregation, CancellationToken cancellationToken)
    {
        if (!knownValues.TryGetLastBefore(path, aggregation, out var last))
        {
            last = await QueryLastKnownBeforeAsync(path, aggregation, cancellationToken).ConfigureAwait(false);
            knownValues.AddLastBefore(path, aggregation, last);
        }

        return last;
    }

    /// <summary>
    /// Finds the newest recorded number before a point in time, however old it is, null when there is none. Asks the stores every time, because a
    /// value can arrive hours after the time for which it is recorded.
    /// </summary>
    public async Task<HistoryPoint?> FindLastSampleBeforeAsync(string path, DateTimeOffset before, CancellationToken cancellationToken)
    {
        HistoryPoint? newest = null;
        foreach (var store in stores)
        {
            var sample = await store.GetLastNumericSampleBeforeAsync(path, before, cancellationToken).ConfigureAwait(false);
            if (sample is not null && (newest is null || sample.Timestamp > newest.Timestamp))
            {
                newest = sample;
            }
        }

        return newest;
    }

    private async Task<(DateTimeOffset Step, double Value)?> QueryLastKnownBeforeAsync(
        string path, string aggregation, CancellationToken cancellationToken)
    {
        var before = Start;
        while (await FindLastSampleBeforeAsync(path, before, cancellationToken).ConfigureAwait(false) is { Timestamp: var timestamp })
        {
            // A sample counts only when its step has a value, because a range that starts earlier sees nothing but the values of the
            // steps. Otherwise the result would depend on where the range starts.
            var stepStart = BucketAlignment.BucketStart(timestamp, Step);
            var (values, _) = await QueryAsync(path, aggregation, stepStart, 1, GetNumber, cancellationToken).ConfigureAwait(false);
            if (!double.IsNaN(values[0]))
            {
                return (stepStart, values[0]);
            }

            before = stepStart;
        }

        return null;
    }

    private static double? GetNumber(HistoryPoint point) => point.Number;

    private static double? GetEnumNumber<T>(HistoryPoint point)
        where T : struct, Enum =>
        point.GetEnum<T>() is { } value ? Convert.ToDouble(value, CultureInfo.InvariantCulture) : null;

    private async Task<double[]> ReadAsync(
        string path,
        string aggregation,
        DateTimeOffset firstStep,
        int stepCount,
        Func<HistoryPoint, double?> getNumber,
        CancellationToken cancellationToken)
    {
        var values = new double[stepCount];
        var knownCount = knownValues.Copy(path, aggregation, firstStep, values);
        if (knownCount < stepCount)
        {
            var (newValues, recordedTime) = await QueryAsync(
                path, aggregation, firstStep + knownCount * Step, stepCount - knownCount, getNumber, cancellationToken).ConfigureAwait(false);
            newValues.CopyTo(values, knownCount);
            knownValues.Add(path, aggregation, firstStep, values, recordedTime);
        }

        return values;
    }

    // Also returns the time that the stores had recorded when they answered.
    private async Task<(double[] Values, List<HistoryCoverage> RecordedTime)> QueryAsync(
        string path,
        string aggregation,
        DateTimeOffset firstStep,
        int stepCount,
        Func<HistoryPoint, double?> getNumber,
        CancellationToken cancellationToken)
    {
        var values = new double[stepCount];
        Array.Fill(values, double.NaN);
        var recordedTime = new List<HistoryCoverage>();

        for (var index = 0; index < stepCount; index += MaximumChunkLength)
        {
            var from = firstStep + index * Step;
            var to = firstStep + Math.Min(stepCount, index + MaximumChunkLength) * Step;
            var query = new HistoryQuery(path, from, to, Step, aggregation, MaximumPoints);
            var series = await stores.QueryHistoryAsync(query, cancellationToken).ConfigureAwait(false);
            if (series.IsTruncated)
            {
                throw new InvalidOperationException($"The history of '{path}' from {from:O} to {to:O} is truncated.");
            }

            recordedTime.AddRange(series.CoverageRanges);
            foreach (var point in series.Points)
            {
                if (getNumber(point) is { } number && double.IsFinite(number))
                {
                    values[(int)((point.Timestamp - firstStep) / Step)] = number;
                }
            }
        }

        return (values, recordedTime);
    }
}
