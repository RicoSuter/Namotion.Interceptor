using System.Collections.Immutable;
using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.History.Abstractions;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Samples.History;

/// <summary>
/// The sample history of a <see cref="SimulatedHouse"/>: what its devices would have recorded before the recording of the real history began.
/// </summary>
/// <remarks>
/// It is kept in memory and records nothing. It only answers for the properties that it has samples of, so it changes nothing about the history of
/// any other one.
/// </remarks>
[Category("Samples")]
[Description("Sample values of a simulated house from before the recording began")]
[DisplayName("Sample history")]
[SubjectIcon("History")]
[ExcludeFromCreation]
[InterceptorSubject]
public partial class SampleHistoryStore : IHistoryStore, ITitleProvider
{
    /// <summary>Below the stores with recorded values, so that these always win.</summary>
    internal const int StorePriority = 0;

    private readonly IHistoryStore _store;
    private readonly IReadOnlySet<string> _paths;
    private readonly Func<string?> _getHousePath;

    /// <param name="store">The values by the path relative to the house.</param>
    /// <param name="paths">The relative paths that the store has values of.</param>
    /// <param name="getHousePath">Gets the present canonical path of the house.</param>
    internal SampleHistoryStore(IHistoryStore store, IReadOnlySet<string> paths, Func<string?> getHousePath)
    {
        _store = store;
        _paths = paths;
        _getHousePath = getHousePath;
        From = store.CoverageRanges[0].From;
        Until = store.CoverageRanges[0].To;
    }

    /// <inheritdoc />
    public string? Title => "Sample history";

    /// <summary>
    /// The time of the first samples.
    /// </summary>
    [State(Position = 1)]
    public partial DateTimeOffset From { get; private set; }

    /// <summary>
    /// The time from which on the history of the house is a recorded one.
    /// </summary>
    [State(Position = 2)]
    public partial DateTimeOffset Until { get; private set; }

    /// <inheritdoc />
    public int Priority => _store.Priority;

    /// <inheritdoc />
    public ImmutableArray<HistoryCoverage> CoverageRanges => _store.CoverageRanges;

    /// <inheritdoc />
    public bool IsRecording => false;

    /// <inheritdoc />
    public IReadOnlySet<string> SupportedAggregations => _store.SupportedAggregations;

    /// <inheritdoc />
    public bool AnswersFor(string propertyPath) => _paths.Contains(GetStorePath(propertyPath));

    /// <inheritdoc />
    public async Task<HistorySeries> QueryAsync(HistoryQuery query, CancellationToken cancellationToken)
    {
        var series = await _store.QueryAsync(query with { PropertyPath = GetStorePath(query.PropertyPath) }, cancellationToken).ConfigureAwait(false);
        return series with { PropertyPath = query.PropertyPath };
    }

    /// <inheritdoc />
    public ValueTask<HistoryPoint?> GetSampleAtOrBeforeAsync(string propertyPath, DateTimeOffset asOf, CancellationToken cancellationToken) =>
        _store.GetSampleAtOrBeforeAsync(GetStorePath(propertyPath), asOf, cancellationToken);

    /// <inheritdoc />
    public ValueTask<HistoryPoint?> GetLastNumericSampleBeforeAsync(string propertyPath, DateTimeOffset before, CancellationToken cancellationToken) =>
        _store.GetLastNumericSampleBeforeAsync(GetStorePath(propertyPath), before, cancellationToken);

    /// <summary>
    /// Gets the path of a property relative to the house, or null for one that is not below it.
    /// </summary>
    internal static string? GetRelativePath(string propertyPath, string housePath)
    {
        var prefix = housePath.EndsWith('/') ? housePath : housePath + "/";
        return propertyPath.StartsWith(prefix, StringComparison.Ordinal) ? propertyPath[prefix.Length..] : null;
    }

    // A path that is not below the house stays absolute, so there are no values for it.
    private string GetStorePath(string propertyPath) =>
        _getHousePath() is { } housePath && GetRelativePath(propertyPath, housePath) is { Length: > 0 } relativePath ? relativePath : propertyPath;
}
