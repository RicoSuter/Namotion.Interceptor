using System.Collections.Immutable;
using HomeBlaze.Abstractions;

namespace HomeBlaze.Virtual.Http;

/// <summary>What an HTTP subject shows about itself at one moment.</summary>
/// <param name="Status">The status of the subject.</param>
/// <param name="IsConnected">Whether the last read of every valid source succeeded.</param>
/// <param name="LastUpdated">The latest successful read of any source, or null.</param>
/// <param name="Message">Everything that needs attention, one after the other, or null.</param>
internal sealed record HttpSubjectStatus(ServiceStatus Status, bool IsConnected, DateTimeOffset? LastUpdated, string? Message)
{
    /// <summary>Computes the status; without side effects, so it can be repeated when something changed meanwhile.</summary>
    /// <param name="attachment">The attachment of the subject, or null while it is detached.</param>
    /// <param name="states">The states of the valid sources.</param>
    /// <param name="entryIssues">What is wrong with the entries, or null.</param>
    /// <param name="waiting">What the integrals wait for, or null.</param>
    public static HttpSubjectStatus Compute(
        HttpAttachment? attachment, ImmutableArray<HttpSourceState> states, string? entryIssues, string? waiting)
    {
        var lastUpdated = states.Max(state => state.LastSuccess);
        if (attachment is null)
        {
            return new HttpSubjectStatus(ServiceStatus.Stopped, false, lastUpdated, null);
        }

        var messages = new List<string>(attachment.SourceIssues);
        if (entryIssues is not null)
        {
            messages.Add(entryIssues);
        }

        var status = GetStatus(messages.Count > 0, attachment.HasSources, states);
        if (status == ServiceStatus.Stopped)
        {
            messages.Add("No source configured");
        }

        messages.AddRange(states.Where(state => state.Error is not null).Select(state => $"{state.Name}: {state.Error}"));
        foreach (var entry in attachment.Entries)
        {
            if (entry.Error is { } error)
            {
                messages.Add($"{entry.Path}: {error}");
            }
        }

        if (waiting is not null)
        {
            messages.Add(waiting);
        }

        return new HttpSubjectStatus(
            status,
            !states.IsEmpty && states.All(state => state.HasSucceeded is true),
            lastUpdated,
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
