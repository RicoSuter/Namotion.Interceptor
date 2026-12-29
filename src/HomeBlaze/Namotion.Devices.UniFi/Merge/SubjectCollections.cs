namespace Namotion.Devices.UniFi.Merge;

/// <summary>
/// Computes the next value of a subject collection property from the current one: the current dictionary when its
/// members are unchanged, otherwise a new one, so a collection instance a property holds is never modified.
/// </summary>
internal static class SubjectCollections
{
    /// <summary>
    /// Patches the subjects of the keys that exist and returns <paramref name="current"/> when the keys are unchanged,
    /// otherwise a new dictionary with the existing subjects and new ones for the new keys. The keys of
    /// <paramref name="infos"/> are unique, which <see cref="UniFiSnapshotValidator.EnsureUniqueKeys"/> checks.
    /// </summary>
    public static Dictionary<TKey, TSubject> SyncOwned<TKey, TSubject, TInfo>(
        Dictionary<TKey, TSubject> current,
        IReadOnlyList<TInfo> infos,
        Func<TInfo, TKey> getKey,
        Func<TInfo, TSubject> create,
        Action<TSubject, TInfo> update)
        where TKey : notnull
    {
        var isChanged = infos.Count != current.Count;
        foreach (var info in infos)
        {
            if (current.TryGetValue(getKey(info), out var subject))
            {
                update(subject, info);
            }
            else
            {
                isChanged = true;
            }
        }

        if (!isChanged)
        {
            return current;
        }

        var next = new Dictionary<TKey, TSubject>(infos.Count);
        foreach (var info in infos)
        {
            var key = getKey(info);
            if (!current.TryGetValue(key, out var subject))
            {
                subject = create(info);
                update(subject, info);
            }

            next[key] = subject;
        }

        return next;
    }

    /// <returns><paramref name="current"/> when it holds exactly <paramref name="members"/>, otherwise a new dictionary of them.</returns>
    public static Dictionary<string, TSubject> Share<TSubject>(Dictionary<string, TSubject> current, List<TSubject>? members, Func<TSubject, string> getKey)
    {
        if (members is null)
        {
            return current.Count == 0 ? current : new Dictionary<string, TSubject>(StringComparer.Ordinal);
        }

        if (HasSameMembers(current, members, getKey))
        {
            return current;
        }

        var next = new Dictionary<string, TSubject>(members.Count, StringComparer.Ordinal);
        foreach (var member in members)
        {
            next[getKey(member)] = member;
        }

        return next;
    }

    /// <returns>
    /// <paramref name="current"/> when <paramref name="members"/> contains all its subjects, otherwise a new dictionary
    /// of the subjects of <paramref name="current"/> that <paramref name="members"/> contains.
    /// </returns>
    public static Dictionary<string, TSubject> Retain<TSubject>(Dictionary<string, TSubject> current, List<TSubject>? members)
        where TSubject : class
    {
        var isRemoved = false;
        foreach (var subject in current.Values)
        {
            if (members is null || !ContainsReference(members, subject))
            {
                isRemoved = true;
                break;
            }
        }

        if (!isRemoved)
        {
            return current;
        }

        var retained = new Dictionary<string, TSubject>(StringComparer.Ordinal);
        if (members is not null)
        {
            foreach (var (key, subject) in current)
            {
                if (ContainsReference(members, subject))
                {
                    retained.Add(key, subject);
                }
            }
        }

        return retained;
    }

    /// <summary>
    /// Adds the value unless it is the one added last: values are added one after the other, so that is where a repeat is.
    /// </summary>
    public static void AddDistinct<T>(Dictionary<string, List<T>> groups, string key, T value) where T : class
    {
        if (groups.TryGetValue(key, out var group) && ReferenceEquals(group[^1], value))
        {
            return;
        }

        AddTo(groups, key, value);
    }

    public static void AddTo<T>(Dictionary<string, List<T>> groups, string key, T value)
    {
        if (!groups.TryGetValue(key, out var group))
        {
            groups[key] = group = [];
        }

        group.Add(value);
    }

    private static bool HasSameMembers<TSubject>(Dictionary<string, TSubject> current, List<TSubject> members, Func<TSubject, string> getKey)
    {
        if (current.Count != members.Count)
        {
            return false;
        }

        foreach (var member in members)
        {
            if (!current.TryGetValue(getKey(member), out var existing) || !ReferenceEquals(existing, member))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ContainsReference<T>(List<T> items, T item) where T : class
    {
        foreach (var candidate in items)
        {
            if (ReferenceEquals(candidate, item))
            {
                return true;
            }
        }

        return false;
    }
}
