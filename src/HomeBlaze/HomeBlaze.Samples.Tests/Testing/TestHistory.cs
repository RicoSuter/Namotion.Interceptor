using System.Collections.Immutable;
using HomeBlaze.History.Abstractions;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Samples.Tests.Testing;

/// <summary>A history store that has recorded some time in which nothing changed.</summary>
[InterceptorSubject]
public partial class TestHistory : IHistoryStore
{
    public TestHistory()
    {
        IsEnabled = true;
    }

    public partial bool IsEnabled { get; set; }

    /// <summary>Whether it could not open, so that it will never have recorded anything.</summary>
    public bool HasFailed { get; set; }

    public bool IsRecording => IsEnabled && !HasFailed;

    public int Priority => 50;

    public ImmutableArray<HistoryCoverage> CoverageRanges { get; set; } = [];

    public IReadOnlySet<string> SupportedAggregations { get; } = new HashSet<string> { HistoryAggregations.Last, HistoryAggregations.TimeWeightedAverage };

    public Task<HistorySeries> QueryAsync(HistoryQuery query, CancellationToken cancellationToken) =>
        Task.FromResult(new HistorySeries(query.PropertyPath, [], false, HistoryCoverage.Clip(CoverageRanges, new HistoryCoverage(query.From, query.To))));

    public ValueTask<HistoryPoint?> GetSampleAtOrBeforeAsync(string propertyPath, DateTimeOffset asOf, CancellationToken cancellationToken) => new((HistoryPoint?)null);

    public ValueTask<HistoryPoint?> GetLastNumericSampleBeforeAsync(string propertyPath, DateTimeOffset before, CancellationToken cancellationToken) => new((HistoryPoint?)null);
}
