using System.Collections.Frozen;

namespace Namotion.Interceptor.Authorization.Internal;

/// <summary>The tags a rule may name, compared ignoring case as rules match tags.</summary>
internal sealed class KnownTags
{
    private readonly FrozenSet<string> _names;
    private readonly string _list;

    private KnownTags(FrozenSet<string> names, string list)
    {
        _names = names;
        _list = list;
    }

    /// <summary>Validates the names; null when <paramref name="tags"/> is null, so that any tag is accepted.</summary>
    /// <exception cref="AuthorizationException">A known tag is empty, has leading or trailing whitespace or contains a control or format character.</exception>
    public static KnownTags? Create(IReadOnlyCollection<string>? tags)
    {
        if (tags is null)
        {
            return null;
        }

        foreach (var tag in tags)
        {
            SelectorText.ThrowIfInvalid(tag, "A known tag has no name.", "Known tag '{0}' has leading or trailing whitespace or an invisible character.");
        }

        return new KnownTags(tags.ToFrozenSet(StringComparer.OrdinalIgnoreCase), string.Join(", ", tags));
    }

    /// <exception cref="AuthorizationException">A tag is not known.</exception>
    public void ThrowIfAnyUnknown(string[] tags, string? roleName)
    {
        foreach (var tag in tags)
        {
            if (!_names.Contains(tag))
            {
                var known = _names.Count == 0 ? "no tags are known" : $"the tags are {_list}";
                throw new AuthorizationException($"Tag '{tag}' of {PolicyCompiler.DescribeOwner(roleName)} is unknown; {known}.");
            }
        }
    }
}
