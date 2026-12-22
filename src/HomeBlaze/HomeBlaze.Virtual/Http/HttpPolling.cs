using System.Collections.Immutable;
using HomeBlaze.Virtual.Dictionaries;
using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Validation;
using Microsoft.Extensions.Logging;

namespace HomeBlaze.Virtual.Http;

/// <summary>
/// Reads the sources of an HTTP subject while started, each in its own loop: at once, then after its interval, counted from
/// the end of a read. An answer sets the entries and dictionaries of its source; a failed read empties the entries and the
/// values of the children of the dictionaries, keeps the children and is tried again sooner. The subject starts it when its
/// context attaches, after the entries became properties, and stops it on detach, both under the lifecycle lock, and
/// updates its status afterwards.
/// </summary>
internal sealed class HttpPolling(HttpSourceReader reader, TimeProvider timeProvider, ILogger logger)
{
    private static readonly TimeSpan LongestRetryDelay = TimeSpan.FromSeconds(30);

    // Guards the fields below and the results of the entries and dictionaries. Start and Stop take it under the lifecycle
    // lock, so nothing is evaluated, published or logged while it is held: an observer may need the lifecycle lock itself.
    // For the same reason a dictionary is reconciled after it is released, and the lock of a dictionary is never taken while
    // it is held.
    private readonly Lock _lock = new();
    private ImmutableArray<HttpSourceState> _states = [];

    // The current run; null while stopped. A loop keeps a result only while its run is the current one.
    private Run? _run;

    /// <summary>
    /// Called after every read, also when no state changed, as the error of an entry may have. Not called by
    /// <see cref="Start"/> and <see cref="Stop"/>. Runs on the thread of a loop, several at once with several sources.
    /// </summary>
    public Action? Changed { get; set; }

    /// <summary>The states of the valid sources since the last start, in their order; they stay after a stop.</summary>
    public ImmutableArray<HttpSourceState> States
    {
        get
        {
            lock (_lock)
            {
                return _states;
            }
        }
    }

    /// <summary>
    /// Begins anew, also while started: empties the entries and the values of the children of the dictionaries, which stay
    /// until the first answer, and reads every valid source. Logs the invalid sources. Does not wait for the loops of an
    /// earlier run, which keep nothing anymore but may still publish and reconcile what they kept before.
    /// </summary>
    /// <param name="label">Names the subject in the log, such as by its path or title.</param>
    /// <param name="sources">The sources by name, as configured; an invalid one is not read and has no state.</param>
    /// <param name="entries">The JSON entries of all sources.</param>
    /// <param name="dictionaries">The dictionaries of all sources.</param>
    /// <param name="readSources">Whether the sources are read; false when the entries did not become properties.</param>
    public void Start(
        string label,
        IReadOnlyDictionary<string, HttpSource> sources,
        ImmutableArray<JsonEntry> entries,
        ImmutableArray<JsonDictionary> dictionaries,
        bool readSources)
    {
        var issues = HttpSourceValidator.Validate(sources);
        ImmutableArray<string> sourceIssues = [.. issues.Select(issue => $"Source {issue.Path}: {issue.Message}")];
        if (!sourceIssues.IsEmpty)
        {
            logger.LogWarning("Not all sources of {Label} are read: {Issues}", label, string.Join("; ", sourceIssues));
        }

        // Not disposed, as a loop may use its token after the run has ended. Without a timer it holds no resources.
        var run = new Run(new CancellationTokenSource(), sources.Count > 0, sourceIssues, entries, dictionaries);
        var runSources = readSources ? CreateRunSources(label, sources, issues, run) : [];
        List<JsonEntry>? changedEntries = null;

        lock (_lock)
        {
            _ = _run?.Cancellation.CancelAsync();
            _run = run;
            _states = [.. runSources.Select(source => new HttpSourceState(source.Name, null, null, null))];
            HttpSourceRead.None.Keep(run.Entries, run.Dictionaries, ref changedEntries);
        }

        Publish(label, changedEntries);
        foreach (var source in runSources)
        {
            // Without the execution context of the caller, so that a loop does not run in its transaction.
            ThreadPool.UnsafeQueueUserWorkItem(runSource => _ = RunAsync(runSource, run), source, preferLocal: false);
        }
    }

    /// <summary>
    /// Ends reading without waiting for a request. An answer that arrives later changes neither entries nor states; what was
    /// kept before may still be published and reconciled. The states stay.
    /// </summary>
    public void Stop()
    {
        lock (_lock)
        {
            // The callbacks of the cancellation run on the thread pool and not on this thread.
            _ = _run?.Cancellation.CancelAsync();
            _run = null;
        }
    }

    /// <summary>Gets the status of the subject as of now; the one of a stopped subject while stopped. Can be called from any thread.</summary>
    /// <param name="entryIssues">What is wrong with the entries, or null.</param>
    public HttpSubjectStatus GetStatus(string? entryIssues)
    {
        lock (_lock)
        {
            return _run is { } run
                ? HttpSubjectStatus.Compute(_states, run.HasSources, run.SourceIssues, run.Entries, run.Dictionaries, entryIssues)
                : HttpSubjectStatus.Stopped(_states);
        }
    }

    internal static TimeSpan GetDelay(TimeSpan interval, bool succeeded) =>
        succeeded || interval < LongestRetryDelay ? interval : LongestRetryDelay;

    private static ImmutableArray<RunSource> CreateRunSources(
        string label, IReadOnlyDictionary<string, HttpSource> sources, ImmutableArray<VirtualPropertyIssue> issues, Run run)
    {
        var invalidNames = issues.Select(issue => issue.Path).ToHashSet();
        return
        [
            .. sources
                .Where(source => !invalidNames.Contains(source.Key))
                .Select((source, index) => new RunSource(
                    index,
                    label,
                    source.Key,
                    new Uri(source.Value.Url!, UriKind.Absolute),
                    source.Value.Interval ?? HttpSource.DefaultInterval,
                    [.. run.Entries.Where(entry => entry.Source == source.Key)],
                    [.. run.Dictionaries.Where(dictionary => dictionary.Source == source.Key)]))
        ];
    }

    private async Task RunAsync(RunSource source, Run run)
    {
        var cancellation = run.Cancellation;
        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                var result = await ReadAsync(source, cancellation.Token).ConfigureAwait(false);
                if (TryKeep(source, run, result, out var changedEntries) is not { } previousState)
                {
                    return;
                }

                try
                {
                    // Also when the run has ended since: the next run publishes only what it changes itself, and its next
                    // answer reconciles the dictionaries again.
                    Publish(source.Label, changedEntries);
                    Reconcile(source, result);
                    NotifyChanged(source.Label);
                    LogChange(source, previousState, result);
                }
                catch (Exception)
                {
                    // Only a logger that throws gets here, so it cannot be logged. The loop has to go on.
                }

                await Task.Delay(GetDelay(source.Interval, result.Error is null), timeProvider, cancellation.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // The run has ended.
        }
    }

    private async Task<HttpSourceRead> ReadAsync(RunSource source, CancellationToken cancellationToken)
    {
        try
        {
            using var document = await reader.ReadAsync(source.Url, cancellationToken).ConfigureAwait(false);
            return HttpSourceRead.Evaluate(document.RootElement, source.Entries, source.Dictionaries);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Also one of the evaluation, as nothing awaits the loop. Only the stack trace of an unexpected exception, as its
            // message can contain the URL.
            var failure = exception as HttpSourceException ?? HttpSourceException.Unexpected(exception);
            return HttpSourceRead.Failed(failure.Message, failure.IsUnexpected ? failure.InnerException?.StackTrace : null);
        }
    }

    // Returns the state before, or null without changing anything when the run is not the current one anymore.
    private HttpSourceState? TryKeep(RunSource source, Run run, HttpSourceRead result, out List<JsonEntry>? changedEntries)
    {
        changedEntries = null;
        lock (_lock)
        {
            if (!ReferenceEquals(_run, run))
            {
                return null;
            }

            // All before one is published, so that an expression over several values does not mix two answers.
            result.Keep(source.Entries, source.Dictionaries, ref changedEntries);

            var previousState = _states[source.Index];
            var lastSuccess = result.Error is null ? timeProvider.GetUtcNow() : previousState.LastSuccess;
            _states = _states.SetItem(source.Index, new HttpSourceState(source.Name, result.Error is null, result.Error, lastSuccess));
            return previousState;
        }
    }

    private void LogChange(RunSource source, HttpSourceState previousState, HttpSourceRead result)
    {
        if (result.Error is null)
        {
            if (previousState.HasSucceeded is false)
            {
                logger.LogInformation("The source {Source} of {Label} answers again.", source.Name, source.Label);
            }
        }
        else if (previousState.HasSucceeded is not false)
        {
            if (result.StackTrace is { } stackTrace)
            {
                logger.LogWarning("The source {Source} of {Label} could not be read: {Reason}\n{StackTrace}", source.Name, source.Label, result.Error, stackTrace);
            }
            else
            {
                logger.LogWarning("The source {Source} of {Label} could not be read: {Reason}", source.Name, source.Label, result.Error);
            }
        }
    }

    private void Publish(string label, List<JsonEntry>? changedEntries)
    {
        if (changedEntries is null)
        {
            return;
        }

        foreach (var entry in changedEntries)
        {
            try
            {
                entry.Publish();
            }
            catch (Exception exception)
            {
                // Thrown by an observer of the value, which must not keep the other values from publishing.
                logger.LogError(exception, "An observer of the JSON property {Path} of {Label} failed.", entry.Path, label);
            }
        }
    }

    private void Reconcile(RunSource source, HttpSourceRead result)
    {
        for (var index = 0; index < source.Dictionaries.Length; index++)
        {
            var dictionary = source.Dictionaries[index];
            try
            {
                dictionary.Reconcile(result.GetDictionaryResult(index));
            }
            catch (Exception exception)
            {
                // Thrown by an observer of the children, which must not keep the other dictionaries from following their answer.
                logger.LogError(exception, "The dictionary {Path} of {Label} could not be updated.", dictionary.Path, source.Label);
            }
        }
    }

    private void NotifyChanged(string label)
    {
        try
        {
            Changed?.Invoke();
        }
        catch (Exception exception)
        {
            // Thrown by an observer of the status, which must not end the loop.
            logger.LogError(exception, "The status of {Label} could not be updated.", label);
        }
    }

    // One start: the cancellation of its loops, and what the subject was configured with, as an editor can write to its
    // configuration afterwards. The entries and dictionaries are those of all sources.
    private sealed record Run(
        CancellationTokenSource Cancellation,
        bool HasSources,
        ImmutableArray<string> SourceIssues,
        ImmutableArray<JsonEntry> Entries,
        ImmutableArray<JsonDictionary> Dictionaries);

    // The index is the one of its state.
    private sealed record RunSource(
        int Index, string Label, string Name, Uri Url, TimeSpan Interval, ImmutableArray<JsonEntry> Entries, ImmutableArray<JsonDictionary> Dictionaries);
}
