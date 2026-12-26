using System.Collections.Immutable;
using HomeBlaze.Virtual.Model;

namespace HomeBlaze.Virtual.Validation;

/// <summary>Checks the sources of an HTTP subject.</summary>
public static class HttpSourceValidator
{
    private static readonly TimeSpan MinimumInterval = TimeSpan.FromSeconds(1);

    // A timer cannot wait longer than about 49 days.
    private static readonly TimeSpan MaximumInterval = TimeSpan.FromDays(30);

    /// <summary>
    /// Gets the first issue of each invalid source, with the name of the source as <see cref="VirtualPropertyIssue.Path"/>.
    /// A message never contains the URL or a part of it.
    /// </summary>
    internal static ImmutableArray<VirtualPropertyIssue> Validate(IReadOnlyDictionary<string, HttpSource>? sources)
    {
        var issues = ImmutableArray.CreateBuilder<VirtualPropertyIssue>();
        if (sources is null)
        {
            return issues.ToImmutable();
        }

        foreach (var (name, source) in sources)
        {
            if (Validate(name, source) is { } issue)
            {
                issues.Add(issue);
            }
        }

        return issues.ToImmutable();
    }

    /// <summary>
    /// Gets the first issue of one source, with its name as <see cref="VirtualPropertyIssue.Path"/>, or null when it is
    /// valid. The message never contains the URL or a part of it.
    /// </summary>
    /// <param name="name">The name of the source.</param>
    /// <param name="source">The source; null when the configuration has a null instead of an object.</param>
    public static VirtualPropertyIssue? Validate(string name, HttpSource? source)
    {
        if (!VirtualPropertyValidator.IsIdentifier(name))
        {
            return new VirtualPropertyIssue(name, VirtualIssueField.Name, VirtualPropertyValidator.NameMessage);
        }

        if (source?.Url is not { } url || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            return new VirtualPropertyIssue(name, VirtualIssueField.Url, "The URL must be an absolute http or https URL.");
        }

        if (uri.UserInfo.Length > 0)
        {
            return new VirtualPropertyIssue(name, VirtualIssueField.Url, "The URL must not contain credentials.");
        }

        if (source.Interval < MinimumInterval)
        {
            return new VirtualPropertyIssue(name, VirtualIssueField.Interval, "The interval must be at least 1 second.");
        }

        return source.Interval > MaximumInterval
            ? new VirtualPropertyIssue(name, VirtualIssueField.Interval, "The interval must be at most 30 days.")
            : null;
    }
}
