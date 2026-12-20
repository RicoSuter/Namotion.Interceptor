using System.Collections.Immutable;
using HomeBlaze.History.Abstractions;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Virtual.Tests.Testing;

/// <summary>A history store with one recorded number for every path; without coverage it is not recording. Persistent unless set otherwise.</summary>
[InterceptorSubject]
public partial class TestHistoryStore : IHistoryStore
{
    public int Priority => 0;

    public ImmutableArray<HistoryCoverage> CoverageRanges { get; set; } = [];

    public IReadOnlySet<string> SupportedAggregations { get; } = new HashSet<string>();

    public bool IsPersistent { get; init; } = true;

    public HistoryPoint? LastSample { get; set; }

    public Exception? Failure { get; set; }

    /// <summary>What a lookup waits for before it answers.</summary>
    public TaskCompletionSource? Delay { get; set; }

    public int LookupCount { get; private set; }

    /// <summary>Runs in a lookup, before it answers.</summary>
    public Action? AfterLookup { get; set; }

    /// <summary>The path of the last lookup.</summary>
    public string? RequestedPath { get; private set; }

    public static TestHistoryStore CreateRecording(double? value = null, DateTimeOffset? timestamp = null, bool isPersistent = true)
    {
        var store = new TestHistoryStore { IsPersistent = isPersistent };
        store.StartRecording();
        store.LastSample = value is null ? null : new HistoryPoint(timestamp ?? DateTimeOffset.UnixEpoch, value, null);
        return store;
    }

    public void StartRecording() =>
        CoverageRanges = [new HistoryCoverage(DateTimeOffset.UnixEpoch, DateTimeOffset.MaxValue)];

    public Task<HistorySeries> QueryAsync(HistoryQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

    public ValueTask<HistoryPoint?> GetSampleAtOrBeforeAsync(string propertyPath, DateTimeOffset asOf, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public ValueTask<HistoryPoint?> GetLastNumericSampleBeforeAsync(string propertyPath, DateTimeOffset before, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public async ValueTask<HistoryPoint?> GetLastRecordedNumberAsync(string propertyPath, CancellationToken cancellationToken)
    {
        if (Failure is not null)
        {
            throw Failure;
        }

        LookupCount++;
        AfterLookup?.Invoke();
        if (Delay is not null)
        {
            await Delay.Task;
        }

        RequestedPath = propertyPath;
        return LastSample;
    }
}
