using System.Collections.Immutable;
using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Runtime;
using HomeBlaze.Virtual.Validation;
using Microsoft.Extensions.Logging;

namespace HomeBlaze.Virtual.Http;

/// <summary>
/// What an HTTP subject does with its sources when its context attaches and detaches: validates them, reads them and
/// computes the status. The subject calls <see cref="Attach"/> and <see cref="Detach"/> from its lifecycle handler, under
/// the lifecycle lock, and updates its status afterwards.
/// </summary>
internal sealed class HttpSourceHost(HttpClient client, VirtualRuntime runtime)
{
    private readonly HttpPolling _polling = new(new HttpSourceReader(client, runtime.TimeProvider), runtime.TimeProvider, runtime.Logger);

    // Null while detached. One object, so that the status never mixes two attaches.
    private volatile HttpAttachment? _attachment;

    /// <summary>Called after every read, on the thread that read; several at once with several sources.</summary>
    public Action? Changed
    {
        get => _polling.Changed;
        set => _polling.Changed = value;
    }

    /// <summary>Begins to read the sources into the JSON entries of the runtime, which must have been added before.</summary>
    /// <param name="label">Names the subject in logs.</param>
    /// <param name="sources">The configured sources; an invalid one is reported and not read.</param>
    /// <param name="hasProperties">Whether the entries became properties; without, no source is read.</param>
    public void Attach(string label, IReadOnlyDictionary<string, HttpSource> sources, bool hasProperties)
    {
        ImmutableArray<string> issues = [.. HttpSourceValidator.Validate(sources).Select(issue => $"Source {issue.Path}: {issue.Message}")];
        if (!issues.IsEmpty)
        {
            runtime.Logger.LogWarning("The HTTP subject {Label} does not read all sources: {Issues}", label, string.Join("; ", issues));
        }

        // Also without a source to read, as the start clears what an earlier attach has read.
        ImmutableArray<JsonEntry> entries = [.. runtime.JsonEntries];
        _polling.Start(label, hasProperties ? sources : ImmutableDictionary<string, HttpSource>.Empty, entries);

        // After the start, so that the status does not pair this attach with the states of an earlier one.
        _attachment = new HttpAttachment(sources.Count > 0, issues, entries);
    }

    /// <summary>Stops reading. From here on <see cref="GetStatus"/> gives the one of a stopped subject.</summary>
    public void Detach()
    {
        _attachment = null;
        _polling.Stop();
    }

    /// <summary>Gets the status of the subject as of now. Can be called from any thread.</summary>
    /// <param name="entryIssues">What is wrong with the entries, or null.</param>
    /// <param name="waiting">What the integrals wait for, or null.</param>
    public HttpSubjectStatus GetStatus(string? entryIssues, string? waiting) =>
        HttpSubjectStatus.Compute(_attachment, _polling.States, entryIssues, waiting);
}
