using System.Collections.Frozen;
using System.Collections.Immutable;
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
    private readonly OptInTags? _optInTags;
    private readonly PathProviderBase _pathProvider;
    private readonly IInterceptorSubject _root;

    private AuthorizationDefinition(
        FrozenDictionary<string, CompiledRole> rolesByName,
        CompiledRule[] systemDeny,
        FrozenDictionary<string, ulong> actionBits,
        IMemberTagProvider tagProvider,
        OptInTags? optInTags,
        PathProviderBase pathProvider,
        IInterceptorSubject root)
    {
        _rolesByName = rolesByName;
        _systemDeny = systemDeny;
        _actionBits = actionBits;
        _tagProvider = tagProvider;
        _optInTags = optInTags;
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
    /// <param name="tagProvider">
    /// Supplies the tags of members, and declares the tags a rule may name as its <see cref="IMemberTagProvider.OptOutTags"/>
    /// and <see cref="IMemberTagProvider.OptInTags"/>, which are read once.
    /// </param>
    /// <exception cref="AuthorizationException">
    /// A role is null, has an invalid name or is defined more than once.
    /// A known action has an invalid name, or there are more than 64 known actions.
    /// A declared tag has an invalid name or is both an opt-out and an opt-in tag, or there are more than 64 opt-in tags.
    /// A system deny rule is invalid, as for the rules under <see cref="Compile"/>.
    /// Every case is listed under "Compile errors" in docs/authorization.md.
    /// </exception>
    public static AuthorizationDefinition Create(
        IReadOnlyCollection<AuthorizationRole> roles,
        IReadOnlyCollection<PermissionRule> systemDenyRules,
        IReadOnlyCollection<PermissionAction> knownActions,
        PathProviderBase pathProvider,
        IInterceptorSubject root,
        IMemberTagProvider tagProvider)
    {
        ArgumentNullException.ThrowIfNull(roles);
        ArgumentNullException.ThrowIfNull(systemDenyRules);
        ArgumentNullException.ThrowIfNull(knownActions);
        ArgumentNullException.ThrowIfNull(pathProvider);
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(tagProvider);

        var rolesByName = RoleClosure.Index(OrEmpty(roles));
        var actionBits = PolicyCompiler.BuildActionBits(OrEmpty(knownActions));

        var optInTags = tagProvider.OptInTags;
        var tags = KnownTags.Create(tagProvider.OptOutTags, optInTags);
        var optIn = OptInTags.Create(optInTags);

        var systemDeny = PolicyCompiler.CompileRules(role: null, [.. OrEmpty(systemDenyRules)], actionBits, pathProvider, tags, optInTags: null);

        var compiledRoles = new Dictionary<string, CompiledRole>(rolesByName.Count, StringComparer.Ordinal);
        foreach (var role in rolesByName.Values)
        {
            compiledRoles.Add(role.Name, CompileRole(role, actionBits, pathProvider, tags, optIn));
        }

        return new AuthorizationDefinition(
            compiledRoles.ToFrozenDictionary(StringComparer.Ordinal),
            systemDeny,
            actionBits,
            tagProvider,
            optIn,
            pathProvider,
            root);
    }

    /// <summary>Builds the policy of a principal holding <paramref name="roleNames"/>, with the roles they include and the system deny rules.</summary>
    /// <param name="roleNames">The roles of the principal; a default <see cref="ImmutableArray{T}"/> reads as empty.</param>
    /// <exception cref="AuthorizationException">
    /// A role name of the principal or an include of its roles is invalid or names no role, or includes form a cycle or
    /// nest more than 64 levels deep.
    /// A rule of those roles is null, has no actions, names an unknown action or tag, or has an invalid selector value.
    /// Every case is listed under "Compile errors" in docs/authorization.md.
    /// </exception>
    public AuthorizationPolicy Compile(IReadOnlyCollection<string> roleNames)
    {
        ArgumentNullException.ThrowIfNull(roleNames);

        var closure = RoleClosure.Resolve(_rolesByName, OrEmpty(roleNames));
        var allow = new List<CompiledRule>();
        var deny = new List<CompiledRule>();
        for (var i = 0; i < closure.Count; i++)
        {
            var compiled = closure[i];
            if (compiled.Error is not null)
            {
                throw new AuthorizationException(compiled.Error);
            }

            allow.AddRange(compiled.Allow);
            deny.AddRange(compiled.Deny);
        }

        deny.AddRange(_systemDeny);
        return new AuthorizationPolicy([.. allow], [.. deny], _actionBits, _tagProvider, _optInTags, _pathProvider, _root);
    }

    // A default ImmutableArray reads as empty, as the array properties of roles and rules do.
    private static IReadOnlyCollection<T> OrEmpty<T>(IReadOnlyCollection<T> items)
        => items is ImmutableArray<T> { IsDefault: true } ? [] : items;

    private static CompiledRole CompileRole(
        AuthorizationRole role, FrozenDictionary<string, ulong> actionBits, PathProviderBase pathProvider, KnownTags knownTags, OptInTags? optInTags)
    {
        try
        {
            return new CompiledRole(
                role,
                PolicyCompiler.CompileRules(role, role.Allow, actionBits, pathProvider, knownTags, optInTags),
                PolicyCompiler.CompileRules(role, role.Deny, actionBits, pathProvider, knownTags, optInTags: null),
                Error: null);
        }
        catch (AuthorizationException exception)
        {
            return new CompiledRole(role, [], [], exception.Message);
        }
    }
}
