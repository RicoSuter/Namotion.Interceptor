using HomeBlaze.Abstractions;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.History.Abstractions;
using HomeBlaze.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Automation.Blazor.Runs;

/// <summary>
/// Loads the recent runs the page of an automation lists: the runs of the last seven days from the history stores of the
/// graph, or without a history store, the last run of each rule. A rule is listed only when the viewer may read the history
/// of its count, outcome and message, or without a history store, read them.
/// </summary>
internal static class RecentRuns
{
    /// <summary>The most runs a load reads from history.</summary>
    public const int MaxRuns = 20;

    private static readonly TimeSpan Window = TimeSpan.FromDays(7);

    private static readonly string[] RunMemberNames =
        [nameof(AutomationRule.RunCount), nameof(AutomationRule.LastRunOutcome), nameof(AutomationRule.LastRunMessage)];

    /// <summary>
    /// Loads the runs. A failure of history is part of the result; a canceled load throws an <see cref="OperationCanceledException"/>.
    /// </summary>
    public static async Task<RecentRunsResult> LoadAsync(
        Automation automation, SubjectPathResolver pathResolver, IUserPermissions permissions, DateTimeOffset now, CancellationToken cancellationToken)
    {
        IHistoryStore[] stores = ((IInterceptorSubject)automation).Context.TryGetService<ISubjectRegistry>()?.KnownSubjects.Keys.OfType<IHistoryStore>().ToArray() ?? [];
        if (stores.Length == 0)
        {
            IReadOnlyList<RunEntry> lastRuns =
            [
                .. automation.GetRulesInOrder()
                    .Where(pair => pair.Value.LastRunOutcome is not null && CanReadRuns(pair.Value, permissions, fromHistory: false))
                    .Select(pair => new RunEntry(null, pair.Value.Name ?? pair.Key, pair.Value.LastRunOutcome, pair.Value.LastRunMessage))
            ];
            return new RecentRunsResult(false, lastRuns, null, false);
        }

        try
        {
            var result = await RunHistory.LoadAsync(stores, GetRunSources(automation, pathResolver, permissions), now - Window, now, MaxRuns, cancellationToken);
            return new RecentRunsResult(true, result.Runs, null, result.IsBehind);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException && !cancellationToken.IsCancellationRequested)
        {
            return new RecentRunsResult(true, [], $"The runs could not be read from history: {exception.Message}", false);
        }
    }

    /// <summary>The number of runs, with a plus when history may hold more than <see cref="MaxRuns"/>.</summary>
    public static string FormatCount(RecentRunsResult result) =>
        result.HasHistory && result.Runs.Count >= MaxRuns
            ? $"{MaxRuns}+"
            : result.Runs.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A hash of the names and run counts of the rules, which changes with every run, for a page to know when to load the runs again.</summary>
    public static int GetKey(Automation automation)
    {
        var hash = new HashCode();
        foreach (var (key, rule) in automation.Rules)
        {
            hash.Add(key);
            hash.Add(rule.Name);
            hash.Add(rule.RunCount);
        }

        return hash.ToHashCode();
    }

    private static IReadOnlyList<RunSource> GetRunSources(Automation automation, SubjectPathResolver pathResolver, IUserPermissions permissions) =>
    [
        .. automation.GetRulesInOrder()
            .Where(pair => CanReadRuns(pair.Value, permissions, fromHistory: true))
            .Select(pair => (pair.Key, pair.Value, Path: pathResolver.GetPath(pair.Value, PathStyle.Canonical)))
            .Where(rule => rule.Path is not null)
            .Select(rule => new RunSource(rule.Value.Name ?? rule.Key, rule.Path!, rule.Value.RunCount))
    ];

    private static bool CanReadRuns(AutomationRule rule, IUserPermissions permissions, bool fromHistory)
    {
        if (rule.TryGetRegisteredSubject() is not { } registered)
        {
            return false;
        }

        foreach (var name in RunMemberNames)
        {
            if (registered.TryGetProperty(name) is not { } member ||
                !(fromHistory ? permissions.CanReadHistory(member) : permissions.CanRead(member)))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>
/// The runs <see cref="RecentRuns"/> loaded, newest first, whether they come from history, why history could not be read,
/// and whether history lags behind the live run counts.
/// </summary>
public sealed record RecentRunsResult(bool HasHistory, IReadOnlyList<RunEntry> Runs, string? Error, bool IsBehind)
{
    public string Caption => HasHistory
        ? "From history: the runs of the last seven days. Runs within about 250 ms can show as one, and a crash can drop runs."
        : "Without a history store: the last run of each rule.";
}
