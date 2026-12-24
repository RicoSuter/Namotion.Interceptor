using System.Collections.Immutable;
using HomeBlaze.History.Abstractions;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Energy.Tests.Testing.Graph;

/// <summary>A history store in the graph that passes everything to another one and can fail or hold its queries.</summary>
[InterceptorSubject]
public partial class TestHistory : IHistoryStore
{
    private static readonly HistoryCoverage Everything = new(DateTimeOffset.MinValue, DateTimeOffset.MaxValue);

    private readonly IHistoryStore _store;
    private int _queryCount;
    private int _closedReads;

    public TestHistory(IHistoryStore store)
    {
        _store = store;
    }

    public int QueryCount => Volatile.Read(ref _queryCount);

    public bool IsFailing { get; set; }

    /// <summary>Without it, the store claims that it has recorded nothing, as one that is still opening its files.</summary>
    public bool IsOpen { get; set; } = true;

    public bool IsRecording { get; set; } = true;

    /// <summary>The next read of its coverage, which comes with the next query, finds the store as if it was not <see cref="IsOpen"/>.</summary>
    public void CloseForOneRead() => _closedReads = 1;

    /// <summary>Without null, the store claims only the recorded time within it.</summary>
    public HistoryCoverage? Limit { get; set; }

    /// <summary>Runs before every query with its number, from 1.</summary>
    public Func<int, CancellationToken, Task> BeforeQuery { get; set; } = (_, _) => Task.CompletedTask;

    public int Priority => _store.Priority;

    public ImmutableArray<HistoryCoverage> CoverageRanges => IsOpen && Interlocked.Exchange(ref _closedReads, 0) == 0
        ? HistoryCoverage.Clip(_store.CoverageRanges, Limit ?? Everything)
        : [];

    public IReadOnlySet<string> SupportedAggregations => _store.SupportedAggregations;

    public async Task<HistorySeries> QueryAsync(HistoryQuery query, CancellationToken cancellationToken)
    {
        var number = Interlocked.Increment(ref _queryCount);
        if (IsFailing)
        {
            throw new IOException("The disk is gone.");
        }

        await BeforeQuery(number, cancellationToken);
        return await _store.QueryAsync(query, cancellationToken);
    }

    public ValueTask<HistoryPoint?> GetSampleAtOrBeforeAsync(string propertyPath, DateTimeOffset asOf, CancellationToken cancellationToken) =>
        _store.GetSampleAtOrBeforeAsync(propertyPath, asOf, cancellationToken);

    public ValueTask<HistoryPoint?> GetLastNumericSampleBeforeAsync(string propertyPath, DateTimeOffset before, CancellationToken cancellationToken) =>
        _store.GetLastNumericSampleBeforeAsync(propertyPath, before, cancellationToken);
}
