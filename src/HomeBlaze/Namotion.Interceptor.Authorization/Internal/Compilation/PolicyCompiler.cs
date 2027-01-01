using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Namotion.Interceptor.Authorization.Internal.Paths;
using Namotion.Interceptor.Registry.Paths;

namespace Namotion.Interceptor.Authorization.Internal.Compilation;

/// <summary>Turns rules into compiled rules: one bit per known action, parsed selectors.</summary>
internal static partial class PolicyCompiler
{
    public const int MaxActions = 64;

    public const ulong ReadBit = 1UL;

    public const ulong WriteBit = 1UL << 1;

    // A C# identifier, without the format characters, which selector values never contain.
    private const string Identifier = @"[\p{L}\p{Nl}_][\p{L}\p{Nl}\p{Mn}\p{Mc}\p{Nd}\p{Pc}]*";

    /// <summary>Creates a policy without rules or known actions, which answers no to every action.</summary>
    public static AuthorizationPolicy CreateDenyAll()
        => new([], [], FrozenDictionary<string, ulong>.Empty, EmptyTagProvider.Instance, optInTags: null, DefaultPathProvider.Instance, root: null);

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
            SelectorText.ThrowIfInvalid(action.Name, "The known actions contain");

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
    /// Compiles the rules of a role, or the system deny rules for a null role, in their order, rejecting a tag that
    /// <paramref name="knownTags"/> does not list. Pass <paramref name="optInTags"/> for allow rules only.
    /// </summary>
    public static CompiledRule[] CompileRules(
        AuthorizationRole? role,
        ImmutableArray<PermissionRule> rules,
        FrozenDictionary<string, ulong> actionBits,
        PathProviderBase pathProvider,
        KnownTags knownTags,
        OptInTags? optInTags)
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

            compiled[index] = CompileRule(role, rule, actionBits, pathProvider, knownTags, optInTags);
        }

        return compiled;
    }

    private static CompiledRule CompileRule(
        AuthorizationRole? role,
        PermissionRule rule,
        FrozenDictionary<string, ulong> actionBits,
        PathProviderBase pathProvider,
        KnownTags knownTags,
        OptInTags? optInTags)
    {
        var roleName = role?.Name;
        if (rule.Actions.IsEmpty)
        {
            throw new AuthorizationException($"A rule of {DescribeOwner(roleName)} has no actions.");
        }

        var actions = 0UL;
        foreach (var action in rule.Actions)
        {
            if (!actionBits.TryGetValue(action.Name, out var bit))
            {
                throw new AuthorizationException($"Action '{action.Name}' of {DescribeOwner(roleName)} is not a known action.");
            }

            actions |= bit;
        }

        var (segmentGlobs, paths) = CompilePaths(Normalize(rule.Paths, roleName, "path"), pathProvider, roleName);
        var types = GetFullTypeNames(rule.Types, roleName);
        var tags = Normalize(rule.Tags, roleName, "tag");
        if (tags is not null)
        {
            knownTags.ThrowIfAnyUnknown(tags, roleName);
            tags = tags.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        return new CompiledRule
        {
            Role = role,
            Rule = rule,
            Actions = actions,
            SegmentGlobs = segmentGlobs,
            Paths = paths,
            MemberGlobs = GetMemberGlobs(paths),
            Types = types,
            Tags = tags,
            NamedOptInTags = tags is null || optInTags is null ? 0 : optInTags.GetBits(tags)
        };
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
            if (!FullTypeName().IsMatch(typeName))
            {
                throw new AuthorizationException(
                    $"A rule of {DescribeOwner(roleName)} has the type '{typeName}', which is not a full type name; use the namespace and name of a type that is not generic, such as 'MyApp.Devices.ILight', without assembly or wildcards, or select by path or tag.");
            }
        }

        return typeNames;
    }

    // Identifiers separated by '.', then the nested types, each after a '+'.
    [GeneratedRegex($@"^({Identifier}\.)+{Identifier}(\+{Identifier})*\z", RegexOptions.ExplicitCapture)]
    private static partial Regex FullTypeName();

    private static string[]? Normalize(ImmutableArray<string> values, string? roleName, string kind)
    {
        if (values.IsDefaultOrEmpty)
        {
            return null;
        }

        var use = $"A rule of {DescribeOwner(roleName)} has the {kind}";
        foreach (var value in values)
        {
            SelectorText.ThrowIfInvalid(value, use);
        }

        return [.. values];
    }
}
