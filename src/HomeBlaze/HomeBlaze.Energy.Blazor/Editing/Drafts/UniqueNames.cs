namespace HomeBlaze.Energy.Blazor.Editing.Drafts;

/// <summary>Creates names for entries that are referred to by their name.</summary>
internal static class UniqueNames
{
    /// <summary>The name itself, or with the next free number behind it.</summary>
    public static string Create(string name, IEnumerable<string> usedNames)
    {
        var used = usedNames.ToHashSet(StringComparer.Ordinal);
        return used.Contains(name)
            ? Enumerable.Range(2, used.Count).Select(number => $"{name} {number}").First(candidate => !used.Contains(candidate))
            : name;
    }
}
