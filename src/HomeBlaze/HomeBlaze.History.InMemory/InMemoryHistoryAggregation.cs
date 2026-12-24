using System.Text.Json;
using HomeBlaze.History.Abstractions;

namespace HomeBlaze.History.InMemory;

/// <summary>
/// Stateless bucket aggregation and stored-sample mapping for the in-memory history store.
/// </summary>
internal static class InMemoryHistoryAggregation
{
    public static HistoryPoint AggregateBucket(
        string aggregation,
        DateTimeOffset bucketStart,
        HistoryCoverage measured,
        ReadOnlySpan<Sample> samples,
        bool isUlong,
        ref double? carriedNumber,
        ref JsonElement? carriedJson)
    {
        switch (aggregation)
        {
            case HistoryAggregations.Count:
                return new HistoryPoint(bucketStart, samples.Length, null);

            case HistoryAggregations.Last:
                if (samples.Length > 0)
                {
                    var lastPoint = ToPoint(samples[^1], isUlong);
                    carriedNumber = lastPoint.Number;
                    carriedJson = lastPoint.Json;
                }

                return new HistoryPoint(bucketStart, carriedNumber, carriedJson);

            case HistoryAggregations.First:
                return samples.Length > 0
                    ? ToPoint(samples[0], isUlong) with { Timestamp = bucketStart }
                    : new HistoryPoint(bucketStart, null, null);

            case HistoryAggregations.Delta:
                return Delta(bucketStart, samples, isUlong, ref carriedNumber);

            case HistoryAggregations.TimeWeightedAverage:
            {
                var (weightedSum, knownTicks) = Integrate(measured, samples, isUlong, ref carriedNumber);
                return new HistoryPoint(bucketStart, knownTicks > 0 ? weightedSum / knownTicks : null, null);
            }

            case HistoryAggregations.Integral:
            {
                var (weightedSum, knownTicks) = Integrate(measured, samples, isUlong, ref carriedNumber);
                return new HistoryIntegralPoint(
                    bucketStart, knownTicks > 0 ? weightedSum / TimeSpan.TicksPerHour : null, TimeSpan.FromTicks(knownTicks));
            }

            default:
                return AggregateNumeric(aggregation, bucketStart, samples, isUlong);
        }
    }

    public static HistoryPoint ToPoint(Sample sample, bool isUlong)
    {
        if (sample.Double is { } doubleValue)
        {
            return new HistoryPoint(sample.Timestamp, doubleValue, null);
        }

        if (sample.Long is { } longValue)
        {
            return new HistoryPoint(sample.Timestamp, longValue, null);
        }

        if (sample.Json is { } json)
        {
            var number = isUlong && json.ValueKind == JsonValueKind.Number
                ? json.GetDouble()
                : (double?)null;
            return new HistoryPoint(sample.Timestamp, number, json);
        }

        return new HistoryPoint(sample.Timestamp, null, null);
    }

    // The held value times how long it held over the measured part in value ticks, and the known ticks. Whole ticks, as in
    // SQLite: summed seconds would round a fully known bucket a tick short of its length. NaN is unknown, as SQLite stores
    // it as JSON, which its numeric scan reads as no value.
    private static (double WeightedSum, long KnownTicks) Integrate(
        HistoryCoverage measured,
        ReadOnlySpan<Sample> samples,
        bool isUlong,
        ref double? carriedNumber)
    {
        double weightedSum = 0;
        long knownTicks = 0;
        var previousTimestamp = measured.From;
        var previousValue = carriedNumber is { } carried && double.IsNaN(carried) ? null : carriedNumber;

        foreach (var sample in samples)
        {
            var ticks = (sample.Timestamp - previousTimestamp).Ticks;
            if (previousValue is { } held && ticks > 0)
            {
                weightedSum += held * ticks;
                knownTicks += ticks;
            }

            // An explicit null terminates LOCF until a later numeric event establishes a value.
            previousValue = Numeric(sample, isUlong) is { } value && !double.IsNaN(value) ? value : null;
            previousTimestamp = sample.Timestamp;
        }

        var tailTicks = (measured.To - previousTimestamp).Ticks;
        if (previousValue is { } tailHeld && tailTicks > 0)
        {
            weightedSum += tailHeld * tailTicks;
            knownTicks += tailTicks;
        }

        carriedNumber = previousValue;
        return (weightedSum, knownTicks);
    }

    private static HistoryPoint Delta(
        DateTimeOffset bucketStart, ReadOnlySpan<Sample> samples, bool isUlong, ref double? carriedNumber)
    {
        // Without a held value the first sample is the baseline and adds nothing. A NaN or infinite reading is no
        // counter reading, as in the SQLite store, which cannot hold NaN as a number.
        var hasValue = carriedNumber is not null;
        var increase = 0d;
        foreach (var sample in samples)
        {
            if (Numeric(sample, isUlong) is not { } value || !double.IsFinite(value))
            {
                continue;
            }

            if (carriedNumber is { } previous)
            {
                increase += HistoryDelta.Step(previous, value);
            }

            carriedNumber = value;
            hasValue = true;
        }

        return new HistoryPoint(bucketStart, hasValue ? increase : null, null);
    }

    // One pass over the bucket's samples, accumulating everything the numeric aggregations need. The
    // previous version materialized a List<double> of the numeric values for every bucket, which for a
    // 1000-bucket query is 1000 list allocations plus the LINQ chain that fills them.
    private static HistoryPoint AggregateNumeric(
        string aggregation,
        DateTimeOffset bucketStart,
        ReadOnlySpan<Sample> samples,
        bool isUlong)
    {
        var count = 0;
        var sum = 0d;
        var minimum = double.PositiveInfinity;
        var maximum = double.NegativeInfinity;

        // Welford: running mean plus the sum of squared deviations from it. Numerically steadier than
        // summing the squares and subtracting, and it needs no second pass over the samples.
        var mean = 0d;
        var sumOfSquaredDeviations = 0d;

        foreach (var sample in samples)
        {
            if (Numeric(sample, isUlong) is not { } value)
            {
                continue;
            }

            count++;
            sum += value;
            if (value < minimum) minimum = value;
            if (value > maximum) maximum = value;

            var delta = value - mean;
            mean += delta / count;
            sumOfSquaredDeviations += delta * (value - mean);
        }

        if (count == 0)
        {
            return new HistoryPoint(bucketStart, null, null);
        }

        double? result = aggregation switch
        {
            HistoryAggregations.SampleAverage => sum / count,
            HistoryAggregations.Minimum => minimum,
            HistoryAggregations.Maximum => maximum,
            HistoryAggregations.Sum => sum,
            HistoryAggregations.StandardDeviation => count < 2
                ? null
                : Math.Sqrt(sumOfSquaredDeviations / (count - 1)),
            _ => throw new HistoryAggregationNotSupportedException(
                aggregation,
                new HashSet<string>(StringComparer.Ordinal)
                {
                    HistoryAggregations.Last,
                    HistoryAggregations.First,
                    HistoryAggregations.Count
                })
        };

        return new HistoryPoint(bucketStart, result, null);
    }

    internal static double? Numeric(Sample sample, bool isUlong)
    {
        if (sample.Double is { } doubleValue)
        {
            return doubleValue;
        }

        if (sample.Long is { } longValue)
        {
            return longValue;
        }

        return isUlong && sample.Json is { ValueKind: JsonValueKind.Number } json
            ? json.GetDouble()
            : null;
    }
}
