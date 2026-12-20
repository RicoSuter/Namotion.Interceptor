using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Validation;

namespace HomeBlaze.Virtual.Blazor.Editing;

/// <summary>An editable copy of the configuration of an HTTP subject, applied to it on save.</summary>
internal sealed class HttpSubjectDraft
{
    private const string DuplicateNameMessage = "The name is used by another source.";

    private readonly List<HttpSourceDraft> _sources;

    private HttpSubjectDraft(List<HttpSourceDraft> sources, VirtualSubjectDraft entries)
    {
        _sources = sources;
        Entries = entries;
    }

    /// <summary>The title and the entries; their sources are <see cref="Sources"/>.</summary>
    public VirtualSubjectDraft Entries { get; }

    public IReadOnlyList<HttpSourceDraft> Sources => _sources;

    public static HttpSubjectDraft From(HttpSubject subject)
    {
        List<HttpSourceDraft> sources = [.. (subject.Sources ?? new Dictionary<string, HttpSource>()).Select(source => HttpSourceDraft.From(source.Key, source.Value))];
        return new HttpSubjectDraft(sources, VirtualSubjectDraft.From(subject.Title, subject.Properties, subject.GetEntries().Rules, sources));
    }

    /// <summary>Adds a source without a URL, with a name that no source has.</summary>
    public HttpSourceDraft AddSource()
    {
        var source = new HttpSourceDraft(VirtualSubjectDraft.UniqueName(_sources.Select(other => other.Name), "Source"));
        _sources.Add(source);
        return source;
    }

    /// <summary>Removes the source; its entries keep its name, which the validator then reports.</summary>
    public void RemoveSource(HttpSourceDraft source) => _sources.Remove(source);

    /// <summary>Finds the source that a JSON entry reads: its own, or else one with its name; null when none has.</summary>
    /// <summary>
    /// Finds the source that a JSON entry reads: its own, or else one with its name, which the entry then refers to, so that
    /// it follows later renames. Null when no source has its name.
    /// </summary>
    public HttpSourceDraft? ResolveSource(VirtualEntryDraft entry)
    {
        if (entry.Source is not { } source || _sources.Contains(source))
        {
            return entry.Source;
        }

        var named = _sources.Find(other => other.Name == source.Name);
        if (named is not null)
        {
            entry.Source = named;
        }

        return named;
    }

    /// <summary>Gets the first issue of each invalid source; a message never contains the URL.</summary>
    public IReadOnlyDictionary<HttpSourceDraft, string> ValidateSources()
    {
        var issues = new Dictionary<HttpSourceDraft, string>();
        foreach (var source in _sources)
        {
            if (_sources.Exists(other => other != source && other.Name == source.Name))
            {
                issues[source] = DuplicateNameMessage;
            }
            else if (HttpSourceValidator.Validate(new Dictionary<string, HttpSource> { [source.Name] = source.ToSource() }) is [var issue, ..])
            {
                issues[source] = issue.Message;
            }
        }

        return issues;
    }

    /// <summary>Writes the title, and new dictionaries of the sources and the entries, which creates the subject again.</summary>
    public void ApplyTo(HttpSubject subject)
    {
        subject.Title = string.IsNullOrWhiteSpace(Entries.Title) ? null : Entries.Title.Trim();
        subject.Sources = ToSources();
        subject.Properties = Entries.ToProperties();
    }

    // The first of sources with the same name wins; the draft reports the others.
    private Dictionary<string, HttpSource>? ToSources()
    {
        if (_sources.Count == 0)
        {
            return null;
        }

        var sources = new Dictionary<string, HttpSource>(StringComparer.Ordinal);
        foreach (var source in _sources)
        {
            sources.TryAdd(source.Name, source.ToSource());
        }

        return sources;
    }
}
