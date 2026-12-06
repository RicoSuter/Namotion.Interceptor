using System.Buffers;
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Namotion.Interceptor.Registry.Paths;

namespace Namotion.Interceptor.Authorization.Internal;

/// <summary>Turns rules into compiled rules: one bit per known action, parsed selectors.</summary>
internal static class PolicyCompiler
{
    public const int MaxActions = 64;

    public const ulong ReadBit = 1UL;

    public const ulong WriteBit = 1UL << 1;

    // The identifier character categories of C#, except format characters, which selector values never contain.
    private const int IdentifierStartCategories =
        1 << (int)UnicodeCategory.UppercaseLetter | 1 << (int)UnicodeCategory.LowercaseLetter |
        1 << (int)UnicodeCategory.TitlecaseLetter | 1 << (int)UnicodeCategory.ModifierLetter |
        1 << (int)UnicodeCategory.OtherLetter | 1 << (int)UnicodeCategory.LetterNumber;

    private const int IdentifierPartCategories = IdentifierStartCategories |
        1 << (int)UnicodeCategory.NonSpacingMark | 1 << (int)UnicodeCategory.SpacingCombiningMark |
        1 << (int)UnicodeCategory.DecimalDigitNumber | 1 << (int)UnicodeCategory.ConnectorPunctuation;

    private static readonly SearchValues<char> GenericTypeNameCharacters = SearchValues.Create("`<>[]");

    /// <summary>Creates a policy without rules or known actions, which answers no to every action.</summary>
    public static AuthorizationPolicy CreateDenyAll()
        => new([], [], [], FrozenDictionary<string, ulong>.Empty, EmptyTagProvider.Instance, DefaultPathProvider.Instance, root: null);

    public static FrozenDictionary<string, ulong> BuildActionBits(IReadOnlyCollection<PermissionAction> knownActions)
    {
        var bits = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase)
        {
            [PermissionAction.Read.Name] = ReadBit,
            [PermissionAction.Write.Name] = WriteBit
        };

        var next = 2;
        foreach (var action in knownActions)
        {
            SelectorText.ThrowIfInvalid(action.Name, "A known action has no name.", "Known action '{0}' has leading or trailing whitespace or an invisible character.");

            if (bits.ContainsKey(action.Name))
            {
                continue;
            }

            if (next >= MaxActions)
            {
                throw new AuthorizationException($"At most {MaxActions} actions are supported.");
            }

            bits[action.Name] = 1UL << next++;
        }

        return bits.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Names the owner of a rule in an error: the role, or the system rules for a null role name.</summary>
    public static string DescribeOwner(string? roleName) => roleName is null ? "the system rules" : $"role '{roleName}'";

    /// <summary>
    /// Compiles the rules of a role, or the system deny rules for a null role, in their order; <paramref name="hasTagProvider"/>
    /// false rejects a rule with tags, which no member would carry, and non-null <paramref name="knownTags"/> rejects a tag it does not list.
    /// </summary>
    public static CompiledRule[] CompileRules(
        AuthorizationRole? role,
        ImmutableArray<PermissionRule> rules,
        FrozenDictionary<string, ulong> actionBits,
        PathProviderBase pathProvider,
        bool hasTagProvider,
        KnownTags? knownTags)
    {
        if (rules.IsDefaultOrEmpty)
        {
            return [];
        }

        var compiled = new CompiledRule[rules.Length];
        for (var index = 0; index < rules.Length; index++)
        {
            var rule = rules[index];
            if (rule is null)
            {
                throw new AuthorizationException($"A rule of {DescribeOwner(role?.Name)} is null.");
            }

            compiled[index] = CompileRule(role, rule, actionBits, pathProvider, hasTagProvider, knownTags);
        }

        return compiled;
    }

    private static CompiledRule CompileRule(
        AuthorizationRole? role,
        PermissionRule rule,
        FrozenDictionary<string, ulong> actionBits,
        PathProviderBase pathProvider,
        bool hasTagProvider,
        KnownTags? knownTags)
    {
        var roleName = role?.Name;
        if (rule.Actions.IsDefaultOrEmpty)
        {
            throw new AuthorizationException($"A rule of {DescribeOwner(roleName)} has no actions.");
        }

        var actions = 0UL;
        foreach (var action in rule.Actions)
        {
            if (string.IsNullOrWhiteSpace(action.Name) || !actionBits.TryGetValue(action.Name, out var bit))
            {
                throw new AuthorizationException($"Action '{action.Name}' of {DescribeOwner(roleName)} is not a known action.");
            }

            actions |= bit;
        }

        var (segmentGlobs, paths) = CompilePaths(Normalize(rule.Paths, roleName, "path"), pathProvider, roleName);
        var compiled = new CompiledRule
        {
            Role = role,
            Rule = rule,
            Actions = actions,
            SegmentGlobs = segmentGlobs,
            Paths = paths,
            MemberGlobs = GetMemberGlobs(paths),
            Types = GetFullTypeNames(rule.Types, roleName),
            Tags = Normalize(rule.Tags, roleName, "tag")
        };

        if (compiled.Tags is not null)
        {
            if (!hasTagProvider)
            {
                // Without a provider no member carries a tag, so a deny with tags would silently never apply.
                throw new AuthorizationException($"A rule of {DescribeOwner(roleName)} selects tags, but no tag provider is given.");
            }

            knownTags?.ThrowIfAnyUnknown(compiled.Tags, roleName);
        }

        return compiled;
    }

    // Splits the patterns into globs over the member's segment and patterns that need the subject's paths. A glob of
    // stars only matches every member, so the selector then matches everything and both are null, as without paths.
    private static (string[]? SegmentGlobs, PathPattern[]? Paths) CompilePaths(string[]? patterns, PathProviderBase pathProvider, string? roleName)
    {
        if (patterns is null)
        {
            return (null, null);
        }

        List<string>? segmentGlobs = null;
        List<PathPattern>? paths = null;
        var matchesEveryMember = false;
        foreach (var text in patterns)
        {
            var pattern = PathPattern.Parse(text, pathProvider, roleName);
            if (pattern.SegmentGlob is { } segmentGlob)
            {
                matchesEveryMember |= segmentGlob.AsSpan().TrimStart('*').IsEmpty;
                (segmentGlobs ??= []).Add(segmentGlob);
            }
            else
            {
                (paths ??= []).Add(pattern);
            }
        }

        return matchesEveryMember ? (null, null) : (segmentGlobs?.ToArray(), paths?.ToArray());
    }

    // Null when a pattern ends in **, so any member's segment can match.
    private static string[]? GetMemberGlobs(PathPattern[]? paths)
    {
        if (paths is null)
        {
            return null;
        }

        var memberGlobs = new string[paths.Length];
        for (var i = 0; i < paths.Length; i++)
        {
            if (paths[i].MemberGlob is not { } memberGlob)
            {
                return null;
            }

            memberGlobs[i] = memberGlob;
        }

        return memberGlobs;
    }

    // Only full names are matched, so a name that no Type.FullName of a subject type can equal, such as a name without
    // its namespace or a generic spelling, would silently match nothing and a deny naming it would not apply; it fails
    // the rule instead.
    private static string[]? GetFullTypeNames(ImmutableArray<string> types, string? roleName)
    {
        var typeNames = Normalize(types, roleName, "type");
        foreach (var typeName in typeNames ?? [])
        {
            var reason = GetInvalidTypeNameReason(typeName);
            if (reason is not null)
            {
                throw new AuthorizationException($"A rule of {DescribeOwner(roleName)} has the type '{typeName}', {reason}");
            }
        }

        return typeNames;
    }

    private static string? GetInvalidTypeNameReason(string typeName)
    {
        var span = typeName.AsSpan();

        // Before the assembly check: a constructed generic type name also contains the ',' of its assembly-qualified arguments.
        if (span.IndexOfAny(GenericTypeNameCharacters) >= 0)
        {
            return "which names a generic type; generic types cannot be selected by type, use paths or tags.";
        }

        if (span.Contains(','))
        {
            return "which is assembly-qualified; name the type without its assembly, such as 'MyApp.Devices.ILight'.";
        }

        if (span.IndexOfAny('*', '?') >= 0)
        {
            return "which is a wildcard; types take no wildcards, use paths or tags.";
        }

        if (!span.Contains('.'))
        {
            return "which is not a full type name; name the type with its namespace, such as 'MyApp.Devices.ILight'.";
        }

        return AreSegmentsIdentifiers(span) ? null : "which is not a type name, such as 'MyApp.Devices.ILight'.";
    }

    // Whether every segment between '.' and '+' is a non-empty C# identifier, with no '.' after a '+', since the full
    // name of a nested type has no namespace after its declaring type.
    private static bool AreSegmentsIdentifiers(ReadOnlySpan<char> typeName)
    {
        var isSegmentStart = true;
        var isNested = false;
        foreach (var rune in typeName.EnumerateRunes())
        {
            if (rune.Value is '.' or '+')
            {
                if (isSegmentStart || (isNested && rune.Value == '.'))
                {
                    return false;
                }

                isNested |= rune.Value == '+';
                isSegmentStart = true;
                continue;
            }

            if (!IsIdentifierRune(rune, isSegmentStart))
            {
                return false;
            }

            isSegmentStart = false;
        }

        return !isSegmentStart;
    }

    private static bool IsIdentifierRune(Rune rune, bool isFirst)
        => rune.Value == '_' ||
           ((isFirst ? IdentifierStartCategories : IdentifierPartCategories) & (1 << (int)Rune.GetUnicodeCategory(rune))) != 0;

    private static string[]? Normalize(ImmutableArray<string> values, string? roleName, string kind)
    {
        if (values.IsDefaultOrEmpty)
        {
            return null;
        }

        var owner = DescribeOwner(roleName);
        var emptyMessageFormat = $"A rule of {{1}} has an empty {kind}.";
        var invalidMessageFormat = $"A rule of {{1}} has the {kind} '{{0}}' with leading or trailing whitespace or an invisible character.";
        foreach (var value in values)
        {
            SelectorText.ThrowIfInvalid(value, emptyMessageFormat, invalidMessageFormat, owner);
        }

        return [.. values];
    }
}
