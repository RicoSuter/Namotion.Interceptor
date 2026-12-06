namespace HomeBlaze.Authorization.Internal;

/// <summary>
/// Distinct role names, sorted and compared ordinally: the key of a cached policy.
/// </summary>
internal sealed class RoleNameSet : IEquatable<RoleNameSet>
{
    private readonly int _hashCode;

    private RoleNameSet(string[] names)
    {
        Names = names;
        var hash = new HashCode();
        foreach (var name in names)
        {
            hash.Add(name, StringComparer.Ordinal);
        }

        _hashCode = hash.ToHashCode();
    }

    /// <summary>The names, each once, sorted ordinally.</summary>
    public string[] Names { get; }

    /// <summary>Creates the set, or returns null when a name is null, empty or whitespace.</summary>
    public static RoleNameSet? TryCreate(IReadOnlyCollection<string> roleNames)
    {
        var names = roleNames.ToArray();

        foreach (var name in names)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }
        }

        Array.Sort(names, StringComparer.Ordinal);
        var distinctCount = names.Length == 0 ? 0 : 1;
        for (var index = 1; index < names.Length; index++)
        {
            if (!string.Equals(names[distinctCount - 1], names[index], StringComparison.Ordinal))
            {
                names[distinctCount++] = names[index];
            }
        }

        if (distinctCount != names.Length)
        {
            Array.Resize(ref names, distinctCount);
        }

        return new RoleNameSet(names);
    }

    public bool Equals(RoleNameSet? other)
    {
        if (other is null || other._hashCode != _hashCode || other.Names.Length != Names.Length)
        {
            return false;
        }

        for (var index = 0; index < Names.Length; index++)
        {
            if (!string.Equals(Names[index], other.Names[index], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    public override bool Equals(object? obj) => Equals(obj as RoleNameSet);

    public override int GetHashCode() => _hashCode;
}
