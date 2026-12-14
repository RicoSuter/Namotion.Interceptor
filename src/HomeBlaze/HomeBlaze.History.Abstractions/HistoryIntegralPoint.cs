namespace HomeBlaze.History.Abstractions;

/// <summary>
/// A bucket point of <see cref="HistoryAggregations.Integral"/>, which also carries how long the value was known in the
/// bucket: recorded and not null, within the part of the bucket that was measured. A bucket with no covered part is a
/// plain <see cref="HistoryPoint"/> with no value.
/// </summary>
/// <param name="Timestamp">The start of the bucket.</param>
/// <param name="Number">The integral in value times hours, or null when the value was never known in the bucket.</param>
/// <param name="KnownDuration">How long the value was known in the bucket.</param>
public record HistoryIntegralPoint(DateTimeOffset Timestamp, double? Number, TimeSpan KnownDuration)
    : HistoryPoint(Timestamp, Number, null);
