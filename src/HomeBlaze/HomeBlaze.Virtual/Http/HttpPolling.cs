using System.Collections.Immutable;
using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Validation;
using Microsoft.Extensions.Logging;

namespace HomeBlaze.Virtual.Http;

/// <summary>
/// Reads the sources of an HTTP subject while started, each in its own loop: at once, then after its interval, counted from
/// the end of a read. An answer sets the entries of its source; a failed read empties them and is tried again sooner.
/// </summary>
internal sealed class HttpPolling(HttpSourceReader reader, TimeProvider timeProvider, ILogger logger)
{
    private static readonly TimeSpan DefaultInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan LongestRetryDelay = TimeSpan.FromSeconds(30);

    // Guards the fields below and the results of the entries. Start and Stop take it under the lifecycle lock, so nothing is
    // evaluated, published or logged while it is held: an observer may need the lifecycle lock itself.
    private readonly Lock _lock = new();
    private ImmutableArray<HttpSourceState> _states = [];

    // Identifies the current run; null while stopped. A loop keeps a result only while its run is the current one.
    private CancellationTokenSource? _run;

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
    /// Begins anew, also while started: empties the entries and reads every valid source. Does not wait for the loops of an
    /// earlier run, which change nothing anymore.
    /// </summary>
    /// <param name="label">Names the subject in the log, such as by its path or title.</param>
    /// <param name="sources">The sources by name; an invalid one is not read and has no state.</param>
    /// <param name="entries">The entries of all sources.</param>
    public void Start(string? label, IReadOnlyDictionary<string, HttpSource> sources, IReadOnlyList<JsonEntry> entries)
    {
        // Not disposed, as a loop may use its token after the run has ended. Without a timer it holds no resources.
        var run = new CancellationTokenSource();
        var runSources = CreateRunSources(label, sources, entries);
        var changedEntries = new List<JsonEntry>();

        lock (_lock)
        {
            _ = _run?.CancelAsync();
            _run = run;
            _states = [.. runSources.Select(source => new HttpSourceState(source.Name, null, null, null))];
            foreach (var entry in entries)
            {
                if (entry.Keep(JsonEntryResult.Empty))
                {
                    changedEntries.Add(entry);
                }
            }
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
    /// kept before may still be published.
    /// </summary>
    public void Stop()
    {
        lock (_lock)
        {
            // The callbacks of the cancellation run on the thread pool and not on this thread.
            _ = _run?.CancelAsync();
            _run = null;
        }
    }

    internal static TimeSpan GetDelay(TimeSpan interval, bool succeeded) =>
        succeeded || interval < LongestRetryDelay ? interval : LongestRetryDelay;

    private static ImmutableArray<RunSource> CreateRunSources(
        string? label, IReadOnlyDictionary<string, HttpSource> sources, IReadOnlyList<JsonEntry> entries)
    {
        var invalidNames = HttpSourceValidator.Validate(sources).Select(issue => issue.Path).ToHashSet();
        return
        [
            .. sources
                .Where(source => !invalidNames.Contains(source.Key))
                .Select((source, index) => new RunSource(
                    index,
                    label,
                    source.Key,
                    new Uri(source.Value.Url!, UriKind.Absolute),
                    source.Value.Interval ?? DefaultInterval,
                    [.. entries.Where(entry => entry.Source == source.Key)]))
        ];
    }

    private async Task RunAsync(RunSource source, CancellationTokenSource run)
    {
        try
        {
            while (!run.IsCancellationRequested)
            {
                var result = await ReadAsync(source, run.Token).ConfigureAwait(false);
                if (TryKeep(source, run, result, out var changedEntries) is not { } previousState)
                {
                    return;
                }

                try
                {
                    // Also when the run has ended since: the next run publishes only what it changes itself.
                    Publish(source.Label, changedEntries);
                    NotifyChanged(source.Label);
                    LogChange(source, previousState, result);
                }
                catch (Exception)
                {
                    // Only a logger that throws gets here, so it cannot be logged. The loop has to go on.
                }

                await Task.Delay(GetDelay(source.Interval, result.Error is null), timeProvider, run.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested)
        {
            // The run has ended.
        }
    }

    private async Task<ReadResult> ReadAsync(RunSource source, CancellationToken cancellationToken)
    {
        try
        {
            using var document = await reader.ReadAsync(source.Url, cancellationToken).ConfigureAwait(false);
            var root = document.RootElement;
            return new ReadResult([.. source.Entries.Select(entry => entry.Evaluate(root))], null);
        }
        catch (HttpSourceException exception)
        {
            return CreateFailure(source, exception.Message);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Nothing awaits the loop. The message of the exception is left out, as it can contain the URL.
            return CreateFailure(source, $"The read failed unexpectedly ({exception.GetType().Name}).", exception.StackTrace);
        }
    }

    private static ReadResult CreateFailure(RunSource source, string error, string? stackTrace = null) =>
        new([.. source.Entries.Select(_ => JsonEntryResult.Empty)], error, stackTrace);

    // Returns the state before, or null without changing anything when the run is not the current one anymore.
    private HttpSourceState? TryKeep(RunSource source, CancellationTokenSource run, ReadResult result, out List<JsonEntry> changedEntries)
    {
        changedEntries = [];
        lock (_lock)
        {
            if (!ReferenceEquals(_run, run))
            {
                return null;
            }

            // All before one is published, so that an expression over several values does not mix two answers.
            for (var index = 0; index < source.Entries.Length; index++)
            {
                if (source.Entries[index].Keep(result.Results[index]))
                {
                    changedEntries.Add(source.Entries[index]);
                }
            }

            var previousState = _states[source.Index];
            var lastSuccess = result.Error is null ? timeProvider.GetUtcNow() : previousState.LastSuccess;
            _states = _states.SetItem(source.Index, new HttpSourceState(source.Name, result.Error is null, result.Error, lastSuccess));
            return previousState;
        }
    }

    private void LogChange(RunSource source, HttpSourceState previousState, ReadResult result)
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

    private void Publish(string? label, List<JsonEntry> changedEntries)
    {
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

    private void NotifyChanged(string? label)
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

    // The index is the one of its state. The entries are copied, as their list is the one of the subject.
    private sealed record RunSource(int Index, string? Label, string Name, Uri Url, TimeSpan Interval, ImmutableArray<JsonEntry> Entries);

    // One result per entry of the source. The error tells why the read failed, or is null; the stack trace is the one of an
    // unexpected exception.
    private sealed record ReadResult(ImmutableArray<JsonEntryResult> Results, string? Error, string? StackTrace = null);
}
