using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace HomeBlaze.Authorization.Internal;

/// <summary>
/// The role names of principals, which are compared by reference. Thread-safe.
/// </summary>
internal sealed class PrincipalRoleNames
{
    private readonly ConcurrentDictionary<object, ImmutableArray<string>> _principals = new(ReferenceEqualityComparer.Instance);

    /// <summary>Records the role names of a principal; <c>null</c> names remove it.</summary>
    public void Set(object principal, IReadOnlyCollection<string>? roleNames)
    {
        if (roleNames is null)
        {
            _principals.TryRemove(principal, out _);
        }
        else
        {
            _principals[principal] = [.. roleNames];
        }
    }

    /// <summary>Counts the principals naming each role, a principal once per name.</summary>
    public Dictionary<string, int> CountPerName()
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (_, roleNames) in _principals)
        {
            for (var i = 0; i < roleNames.Length; i++)
            {
                // A name the principal holds twice counts once; a principal holds few names.
                var name = roleNames[i];
                if (name is not null && roleNames.IndexOf(name, 0, i) < 0)
                {
                    counts[name] = counts.GetValueOrDefault(name) + 1;
                }
            }
        }

        return counts;
    }
}
