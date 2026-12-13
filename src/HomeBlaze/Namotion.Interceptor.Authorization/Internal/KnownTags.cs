using System.Collections.Frozen;
using System.Collections.Immutable;

namespace Namotion.Interceptor.Authorization.Internal;

/// <summary>The tags a rule may name, the opt-out and opt-in tags of the tag provider, compared ignoring case as rules match tags.</summary>
internal sealed class KnownTags
{
    private readonly FrozenSet<string> _names;
    private readonly string _list;

    private KnownTags(FrozenSet<string> names, string list, OptInTags? optIn)
    {
        _names = names;
        _list = list;
        OptIn = optIn;
    }

    /// <summary>Gets the opt-in tags, or null when there are none.</summary>
    public OptInTags? OptIn { get; }

    /// <summary>Validates the names; a default array reads as empty.</summary>
    /// <exception cref="AuthorizationException">
    /// A tag is empty, has leading or trailing whitespace or contains a control or format character, or is both an
    /// opt-out and an opt-in tag, or there are more than 64 opt-in tags.
    /// </exception>
    public static KnownTags Create(ImmutableArray<string> optOutTags, ImmutableArray<string> optInTags)
    {
        optOutTags = optOutTags.IsDefault ? [] : optOutTags;
        optInTags = optInTags.IsDefault ? [] : optInTags;
        foreach (var tag in optOutTags)
        {
            SelectorText.ThrowIfInvalid(tag, "An opt-out tag has no name.", "Opt-out tag '{0}' has leading or trailing whitespace or an invisible character.");
        }

        var optOut = optOutTags.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in optInTags)
        {
            SelectorText.ThrowIfInvalid(tag, "An opt-in tag has no name.", "Opt-in tag '{0}' has leading or trailing whitespace or an invisible character.");
            if (optOut.Contains(tag))
            {
                throw new AuthorizationException($"Tag '{tag}' is both an opt-out and an opt-in tag.");
            }
        }

        string[] all = [.. optOutTags, .. optInTags];
        return new KnownTags(all.ToFrozenSet(StringComparer.OrdinalIgnoreCase), string.Join(", ", all), OptInTags.Create(optInTags));
    }

    /// <exception cref="AuthorizationException">A tag is not known.</exception>
    public void ThrowIfAnyUnknown(string[] tags, string? roleName)
    {
        foreach (var tag in tags)
        {
            if (!_names.Contains(tag))
            {
                var known = _names.Count == 0 ? "the tag provider declares no tags" : $"the tags are {_list}";
                throw new AuthorizationException($"Tag '{tag}' of {PolicyCompiler.DescribeOwner(roleName)} is unknown; {known}.");
            }
        }
    }
}
