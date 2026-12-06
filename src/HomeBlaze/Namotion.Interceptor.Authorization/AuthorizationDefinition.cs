using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Namotion.Interceptor.Authorization.Internal;
using Namotion.Interceptor.Registry.Paths;

namespace Namotion.Interceptor.Authorization;

/// <summary>
/// The roles, system deny rules and known actions of an application, validated and compiled once, from which
/// <see cref="Compile"/> builds the policy of each principal. A broken role fails only the principals that hold or
/// include it. Immutable and safe to share across threads.
/// </summary>
public sealed class AuthorizationDefinition
{
    private readonly FrozenDictionary<string, CompiledRole> _rolesByName;
    private readonly CompiledRule[] _systemDeny;
    private readonly FrozenDictionary<string, ulong> _actionBits;
    private readonly IMemberTagProvider _tagProvider;
    private readonly PathProviderBase _pathProvider;
    private readonly IInterceptorSubject _root;

    private AuthorizationDefinition(
        FrozenDictionary<string, CompiledRole> rolesByName,
        CompiledRule[] systemDeny,
        FrozenDictionary<string, ulong> actionBits,
        IMemberTagProvider tagProvider,
        PathProviderBase pathProvider,
        IInterceptorSubject root)
    {
        _rolesByName = rolesByName;
        _systemDeny = systemDeny;
        _actionBits = actionBits;
        _tagProvider = tagProvider;
        _pathProvider = pathProvider;
        _root = root;
    }

    /// <summary>
    /// Validates the role names, the known actions and the system deny rules, and compiles the rules of every role. A
    /// role whose rules are invalid does not fail the definition; <see cref="Compile"/> throws its error for every
    /// principal holding or including it. A default <see cref="ImmutableArray{T}"/> passed for a collection reads as empty.
    /// </summary>
    /// <param name="roles">All roles, by which principals' role names and includes are resolved.</param>
    /// <param name="systemDenyRules">Deny rules of the application that no role can override.</param>
    /// <param name="knownActions">Every action a rule may name; <see cref="PermissionAction.Read"/> and <see cref="PermissionAction.Write"/> are always known. At most 64.</param>
    /// <param name="pathProvider">Defines path syntax and builds the paths that patterns are matched against.</param>
    /// <param name="root">The root subject of the application graph. Paths start at this instance while it is registered and parentless.</param>
    /// <param name="tagProvider">Supplies the tags of members; required when a rule selects tags.</param>
    /// <param name="knownTags">Every tag a rule may name, compared ignoring case; null accepts any tag.</param>
    /// <exception cref="AuthorizationException">
    /// A role is null, has no name, has a name with leading or trailing whitespace or a control or format character, or
    /// is defined more than once.
    /// A system deny rule is invalid, as listed for rules under <see cref="Compile"/>.
    /// A known action has no name, has a name with leading or trailing whitespace or a control or format character, or
    /// there are more than 64 known actions.
    /// A known tag is empty, has leading or trailing whitespace or a control or format character.
    /// </exception>
    public static AuthorizationDefinition Create(
        IReadOnlyCollection<AuthorizationRole> roles,
        IReadOnlyCollection<PermissionRule> systemDenyRules,
        IReadOnlyCollection<PermissionAction> knownActions,
        PathProviderBase pathProvider,
        IInterceptorSubject root,
        IMemberTagProvider? tagProvider = null,
        IReadOnlyCollection<string>? knownTags = null)
    {
        ArgumentNullException.ThrowIfNull(roles);
        ArgumentNullException.ThrowIfNull(systemDenyRules);
        ArgumentNullException.ThrowIfNull(knownActions);
        ArgumentNullException.ThrowIfNull(pathProvider);
        ArgumentNullException.ThrowIfNull(root);

        var rolesByName = RoleClosure.Index(OrEmpty(roles));
        var actionBits = PolicyCompiler.BuildActionBits(OrEmpty(knownActions));

        var tags = KnownTags.Create(knownTags is null ? null : OrEmpty(knownTags));

        var hasTagProvider = tagProvider is not null;
        var systemDeny = PolicyCompiler.CompileRules(role: null, [.. OrEmpty(systemDenyRules)], actionBits, pathProvider, hasTagProvider, tags);

        var compiledRoles = new Dictionary<string, CompiledRole>(rolesByName.Count, StringComparer.Ordinal);
        foreach (var role in rolesByName.Values)
        {
            compiledRoles.Add(role.Name, CompileRole(role, actionBits, pathProvider, hasTagProvider, tags));
        }

        return new AuthorizationDefinition(
            compiledRoles.ToFrozenDictionary(StringComparer.Ordinal),
            systemDeny,
            actionBits,
            tagProvider ?? EmptyTagProvider.Instance,
            pathProvider,
            root);
    }

    /// <summary>Builds the policy of a principal holding <paramref name="roleNames"/>, with the roles they include and the system deny rules.</summary>
    /// <param name="roleNames">The roles of the principal; a default <see cref="ImmutableArray{T}"/> reads as empty.</param>
    /// <exception cref="AuthorizationException">
    /// A role name or include name of the principal's roles and the roles they include is empty, has leading or trailing
    /// whitespace or a control or format character, or names no role of the definition; includes form a cycle, or are
    /// nested more than 64 levels deep.
    /// A rule of those roles is null, has no actions, names an unknown action, has a path pattern, type or tag value that
    /// is empty, has leading or trailing whitespace or contains a control or format character, has a type that is not a
    /// full type name as described for <see cref="PermissionRule.Types"/>, selects tags while no tag provider is given,
    /// or names a tag that is not known.
    /// A path pattern of those rules starts with the provider's separator, '.' or '/', is malformed, has an empty segment (a doubled
    /// or trailing separator), has a segment with leading or trailing whitespace, or matches no member because its last
    /// segment has an index.
    /// </exception>
    public AuthorizationPolicy Compile(IReadOnlyCollection<string> roleNames)
    {
        ArgumentNullException.ThrowIfNull(roleNames);

        var closure = RoleClosure.Resolve(_rolesByName, OrEmpty(roleNames));
        var roles = new AuthorizationRole[closure.Count];
        var allow = new List<CompiledRule>();
        var deny = new List<CompiledRule>();
        for (var i = 0; i < closure.Count; i++)
        {
            var compiled = closure[i];
            if (compiled.Error is not null)
            {
                throw new AuthorizationException(compiled.Error);
            }

            roles[i] = compiled.Role;
            allow.AddRange(compiled.Allow);
            deny.AddRange(compiled.Deny);
        }

        deny.AddRange(_systemDeny);
        return new AuthorizationPolicy(
            ImmutableCollectionsMarshal.AsImmutableArray(roles), [.. allow], [.. deny], _actionBits, _tagProvider, _pathProvider, _root);
    }

    // A default ImmutableArray reads as empty, as the array properties of roles and rules do.
    private static IReadOnlyCollection<T> OrEmpty<T>(IReadOnlyCollection<T> items)
        => items is ImmutableArray<T> { IsDefault: true } ? [] : items;

    private static CompiledRole CompileRole(
        AuthorizationRole role, FrozenDictionary<string, ulong> actionBits, PathProviderBase pathProvider, bool hasTagProvider, KnownTags? knownTags)
    {
        try
        {
            return new CompiledRole(
                role,
                PolicyCompiler.CompileRules(role, role.Allow, actionBits, pathProvider, hasTagProvider, knownTags),
                PolicyCompiler.CompileRules(role, role.Deny, actionBits, pathProvider, hasTagProvider, knownTags),
                Error: null);
        }
        catch (AuthorizationException exception)
        {
            return new CompiledRole(role, [], [], exception.Message);
        }
    }
}
