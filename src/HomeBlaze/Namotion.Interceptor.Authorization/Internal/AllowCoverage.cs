using System.Collections.Frozen;

namespace Namotion.Interceptor.Authorization.Internal;

/// <summary>
/// Which actions the allow rules of a policy list, precomputed as action bitmasks so that
/// <see cref="AuthorizationPolicy.MayAllow"/> neither walks the rules nor allocates.
/// </summary>
internal sealed class AllowCoverage
{
    private readonly ulong _anyRule;
    private readonly ulong _ruleWithoutTags;
    private readonly FrozenDictionary<string, ulong> _namedTags;
    private readonly OptInTags? _optInTags;

    private AllowCoverage(ulong anyRule, ulong ruleWithoutTags, FrozenDictionary<string, ulong> namedTags, OptInTags? optInTags)
    {
        _anyRule = anyRule;
        _ruleWithoutTags = ruleWithoutTags;
        _namedTags = namedTags;
        _optInTags = optInTags;
    }

    public static AllowCoverage Create(CompiledRule[] allow, OptInTags? optInTags)
    {
        var anyRule = 0UL;
        var ruleWithoutTags = 0UL;
        var namedTags = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in allow)
        {
            anyRule |= rule.Actions;
            if (rule.Tags is not { Length: > 0 })
            {
                ruleWithoutTags |= rule.Actions;
                continue;
            }

            foreach (var tag in rule.Tags)
            {
                namedTags[tag] = namedTags.GetValueOrDefault(tag) | rule.Actions;
            }
        }

        return new AllowCoverage(anyRule, ruleWithoutTags, namedTags.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase), optInTags);
    }

    /// <summary>Whether an allow rule lists the action (<paramref name="bit"/> is its action bit) and covers <paramref name="tag"/>, or any tag when it is null.</summary>
    public bool MayAllow(ulong bit, string? tag)
    {
        if (tag is null)
        {
            return (_anyRule & bit) != 0;
        }

        if ((_namedTags.GetValueOrDefault(tag) & bit) != 0)
        {
            return true;
        }

        return (_ruleWithoutTags & bit) != 0 && _optInTags?.Contains(tag) != true;
    }
}
