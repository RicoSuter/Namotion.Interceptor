using System.Collections.Immutable;
using HomeBlaze.Abstractions;
using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Lists;

namespace HomeBlaze.Virtual.Http;

/// <summary>What an HTTP subject shows about itself at one moment.</summary>
/// <param name="Status">The status of the subject.</param>
/// <param name="IsConnected">Whether the last read of every valid source succeeded.</param>
/// <param name="LastUpdated">The latest successful read of any source, or null.</param>
/// <param name="Message">Everything that needs attention, one after the other, or null.</param>
internal sealed record HttpSubjectStatus(ServiceStatus Status, bool IsConnected, DateTimeOffset? LastUpdated, string? Message)
{
    /// <summary>Gets the status of a subject that does not read.</summary>
    /// <param name="states">The states of the sources of the last start.</param>
    public static HttpSubjectStatus Stopped(ImmutableArray<HttpSourceState> states) =>
        new(ServiceStatus.Stopped, false, states.Max(state => state.LastSuccess), null);

    /// <summary>Computes the status of a subject that reads; without side effects, so it can be repeated when something changed meanwhile.</summary>
    /// <param name="states">The states of the valid sources.</param>
    /// <param name="hasSources">Whether there are sources, valid or not.</param>
    /// <param name="sourceIssues">What is wrong with the sources.</param>
    /// <param name="entries">The JSON entries of all sources.</param>
    /// <param name="lists">The lists of all sources; only under the polling lock, which guards their messages.</param>
    /// <param name="entryIssues">What is wrong with the entries, or null.</param>
    /// <param name="waiting">What the integrals wait for, or null.</param>
    public static HttpSubjectStatus Compute(
        ImmutableArray<HttpSourceState> states,
        bool hasSources,
        ImmutableArray<string> sourceIssues,
        ImmutableArray<JsonEntry> entries,
        ImmutableArray<JsonList> lists,
        string? entryIssues,
        string? waiting)
    {
        var messages = new List<string>(sourceIssues);
        if (entryIssues is not null)
        {
            messages.Add(entryIssues);
        }

        var status = GetStatus(messages.Count > 0, hasSources, states);
        if (status == ServiceStatus.Stopped)
        {
            messages.Add("No source configured");
        }

        messages.AddRange(states.Where(state => state.Error is not null).Select(state => $"Source {state.Name}: {state.Error}"));
        foreach (var entry in entries)
        {
            if (entry.Error is { } error)
            {
                messages.Add($"{entry.Path}: {error}");
            }
        }

        foreach (var list in lists)
        {
            messages.AddRange(list.GetMessages());
        }

        if (waiting is not null)
        {
            messages.Add(waiting);
        }

        return new HttpSubjectStatus(
            status,
            !states.IsEmpty && states.All(state => state.HasSucceeded is true),
            states.Max(state => state.LastSuccess),
            messages.Count == 0 ? null : string.Join("; ", messages));
    }

    private static ServiceStatus GetStatus(bool hasIssues, bool hasSources, ImmutableArray<HttpSourceState> states)
    {
        if (hasIssues)
        {
            return ServiceStatus.Error;
        }

        if (!hasSources)
        {
            return ServiceStatus.Stopped;
        }

        if (states.Any(state => state.HasSucceeded is null))
        {
            return ServiceStatus.Starting;
        }

        return states.All(state => state.HasSucceeded is false) ? ServiceStatus.Error : ServiceStatus.Running;
    }
}
