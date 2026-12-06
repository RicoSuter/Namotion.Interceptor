using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Immutable;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;

namespace HomeBlaze.Authorization.Internal;

/// <summary>
/// The roles of the graph at one version, with the policies compiled from them and the statuses they give the
/// <see cref="Authorization"/> and <see cref="Role"/> subjects. Immutable apart from the caches of policies, which are
/// thread-safe.
/// </summary>
internal sealed class AuthorizationSnapshot
{
    /// <summary>The status of every <see cref="Authorization"/> and of their roles while several exist.</summary>
    internal const string SeveralAuthorizationsStatus =
        "Only one Authorization subject is allowed; remove the others. Custom roles are unavailable until then.";

    private readonly PathProviderBase _pathProvider;
    private readonly ImmutableArray<AuthorizationRole> _roles;
    private readonly Dictionary<string, string> _unavailableRoles;
    private readonly string? _customRolesError;
    private readonly ConcurrentDictionary<RoleNameSet, AuthorizationResult>[] _policies = CreateCaches<AuthorizationResult>();
    private readonly ConcurrentDictionary<RoleNameSet, PrincipalPolicy>[] _principals = CreateCaches<PrincipalPolicy>();

    // Null while the root of the graph is not loaded.
    private readonly RoleCompiler? _compiler;

    private static ConcurrentDictionary<RoleNameSet, TValue>[] CreateCaches<TValue>()
    {
        var caches = new ConcurrentDictionary<RoleNameSet, TValue>[Enum.GetValues<PrincipalKind>().Length];
        for (var index = 0; index < caches.Length; index++)
        {
            caches[index] = new();
        }

        return caches;
    }

    private AuthorizationSnapshot(
        long version,
        PathProviderBase pathProvider,
        ImmutableArray<AuthorizationRole> roles,
        Dictionary<string, string> unavailableRoles,
        string? customRolesError,
        IInterceptorSubject? root)
    {
        Version = version;
        Root = root;
        _pathProvider = pathProvider;
        _roles = roles;
        _unavailableRoles = unavailableRoles;
        UnavailableRoles = unavailableRoles.AsReadOnly();
        _customRolesError = customRolesError;
        _compiler = root is null ? null : new RoleCompiler(roles, pathProvider, root);
        RoleNames = ImmutableArray.CreateRange(roles, static role => role.Name);
    }

    /// <summary>The version of the graph's roles this snapshot was built from.</summary>
    public long Version { get; }

    /// <summary>The root of the graph the policies were compiled with, or null while it is not loaded.</summary>
    public IInterceptorSubject? Root { get; }

    /// <summary>Whether this snapshot was built from <paramref name="version"/> and <paramref name="root"/>.</summary>
    public bool IsCurrent(long version, IInterceptorSubject? root) => Version == version && ReferenceEquals(Root, root);

    /// <summary>The names of the built-in roles, then of the usable custom roles ordered by name.</summary>
    public IReadOnlyList<string> RoleNames { get; }

    /// <summary>The custom roles that exist but cannot be used, by name, with the reason.</summary>
    public IReadOnlyDictionary<string, string> UnavailableRoles { get; }

    /// <summary>The status of each <see cref="Authorization"/> subject.</summary>
    public ImmutableArray<(Authorization Authorization, string? Status)> AuthorizationStatuses { get; private set; } = [];

    /// <summary>The status and warning of each <see cref="Role"/> subject.</summary>
    public ImmutableArray<(Role Role, string? Status, string? Warning)> RoleStatuses { get; private set; } = [];

    /// <summary>
    /// Builds the snapshot from the <see cref="Authorization"/> subjects among <paramref name="knownSubjects"/>, compiling
    /// each usable custom role on its own for its status, and checking the path patterns of each that compiles against
    /// <paramref name="root"/> for its warning. While <paramref name="root"/> is null, every policy denies everything and
    /// the statuses report only the errors found without compiling.
    /// </summary>
    public static AuthorizationSnapshot Build(
        long version,
        IReadOnlyDictionary<IInterceptorSubject, RegisteredSubject> knownSubjects,
        PathProviderBase pathProvider,
        IInterceptorSubject? root)
    {
        var authorizations = knownSubjects.Keys.OfType<Authorization>().ToList();
        var authorizationStatuses = ImmutableArray.CreateBuilder<(Authorization, string?)>(authorizations.Count);
        var roleStatuses = ImmutableArray.CreateBuilder<(Role, string?, string?)>();
        var unavailableRoles = new Dictionary<string, string>(StringComparer.Ordinal);
        List<KeyValuePair<string, Role>> customRoles = [];
        var allRoles = BuiltInRoles.All;
        string? customRolesError = null;

        if (authorizations.Count > 1)
        {
            customRolesError = SeveralAuthorizationsStatus;
            foreach (var authorization in authorizations)
            {
                authorizationStatuses.Add((authorization, customRolesError));
                foreach (var (name, role) in GetRoles(authorization))
                {
                    roleStatuses.Add((role, customRolesError, null));
                    if (!BuiltInRoles.IsBuiltIn(name))
                    {
                        unavailableRoles.TryAdd(name, customRolesError);
                    }
                }
            }
        }
        else if (authorizations.Count == 1)
        {
            authorizationStatuses.Add((authorizations[0], null));
            (customRoles, allRoles) = ClassifyByName(
                GetRoles(authorizations[0]),
                static entry => entry.Key,
                static entry => ToAuthorizationRole(entry.Key, entry.Value),
                unavailableRoles,
                (entry, nameError) => roleStatuses.Add((entry.Value, nameError, null)));
        }

        var snapshot = new AuthorizationSnapshot(version, pathProvider, allRoles, unavailableRoles, customRolesError, root);

        snapshot.AddCustomRoleStatuses(customRoles, knownSubjects, roleStatuses);
        snapshot.AuthorizationStatuses = authorizationStatuses.ToImmutable();
        snapshot.RoleStatuses = roleStatuses.ToImmutable();
        return snapshot;
    }

    /// <summary>
    /// Builds a snapshot of the built-in roles and <paramref name="customRoles"/>, as the complete set of custom roles,
    /// to compile policies with; a custom role whose name cannot be used is unavailable. It has no
    /// statuses, and its version is 0, which no version of the graph has. Its policies start their paths at
    /// <see cref="RoleCompiler.ValidationRoot"/>, outside the graph, so only whether they compile is of use.
    /// </summary>
    public static AuthorizationSnapshot BuildCandidate(IReadOnlyList<AuthorizationRole> customRoles, PathProviderBase pathProvider)
    {
        var unavailableRoles = new Dictionary<string, string>(StringComparer.Ordinal);
        var (_, allRoles) = ClassifyByName(customRoles, static role => role.Name, static role => role, unavailableRoles, onNameError: null);
        return new AuthorizationSnapshot(version: 0, pathProvider, allRoles, unavailableRoles, customRolesError: null, RoleCompiler.ValidationRoot);
    }

    // The custom roles whose name can be used, ordered by name, and the built-in roles followed by those. Each other one
    // is passed to onNameError with the reason, and added to unavailableRoles unless its name is that of a built-in role,
    // which then means the built-in role.
    private static (List<T> Usable, ImmutableArray<AuthorizationRole> AllRoles) ClassifyByName<T>(
        IReadOnlyList<T> roles,
        Func<T, string> getName,
        Func<T, AuthorizationRole> toRole,
        Dictionary<string, string> unavailableRoles,
        Action<T, string>? onNameError)
    {
        var usableRoles = new List<T>(roles.Count);
        foreach (var role in roles)
        {
            var name = getName(role);
            if (GetNameError(name) is not { } nameError)
            {
                usableRoles.Add(role);
                continue;
            }

            onNameError?.Invoke(role, nameError);
            if (!BuiltInRoles.IsBuiltIn(name))
            {
                unavailableRoles.TryAdd(name, nameError);
            }
        }

        usableRoles.Sort((left, right) => StringComparer.Ordinal.Compare(getName(left), getName(right)));

        var allRoles = ImmutableArray.CreateBuilder<AuthorizationRole>(BuiltInRoles.All.Length + usableRoles.Count);
        allRoles.AddRange(BuiltInRoles.All);
        foreach (var role in usableRoles)
        {
            allRoles.Add(toRole(role));
        }

        return (usableRoles, allRoles.MoveToImmutable());
    }

    /// <summary>Gets the cached or newly compiled policy of a principal holding the role names.</summary>
    public AuthorizationResult GetPolicy(IReadOnlyCollection<string> roleNames, PrincipalKind kind)
    {
        if (roleNames.Count == 0)
        {
            return new AuthorizationResult(AuthorizationPolicy.DenyAll, "No roles are assigned.");
        }

        var key = RoleNameSet.TryCreate(roleNames);
        if (key is null)
        {
            return new AuthorizationResult(AuthorizationPolicy.DenyAll, "A role name is empty.");
        }

        var policies = _policies[(int)kind];
        if (policies.TryGetValue(key, out var cached))
        {
            return cached;
        }

        return policies.GetOrAdd(key, Compile(key.Names, kind));
    }

    /// <summary>
    /// Gets the policy, role closure, roles with deny rules and whether the principal is a full administrator, all from
    /// this snapshot; cached per distinct set of names and kind, as policies are.
    /// </summary>
    public PrincipalPolicy GetPrincipal(IReadOnlyCollection<string> roleNames, PrincipalKind kind)
    {
        var key = RoleNameSet.TryCreate(roleNames);
        if (key is null)
        {
            return CreatePrincipal(roleNames, kind);
        }

        var principals = _principals[(int)kind];
        if (principals.TryGetValue(key, out var cached))
        {
            return cached;
        }

        return principals.GetOrAdd(key, CreatePrincipal(key.Names, kind));
    }

    private PrincipalPolicy CreatePrincipal(IReadOnlyCollection<string> roleNames, PrincipalKind kind)
    {
        var roleClosure = AuthorizationServiceRoleExtensions.GetClosureIn(this, roleNames);
        return new PrincipalPolicy(
            this,
            GetPolicy(roleNames, kind),
            kind,
            roleClosure.ToFrozenSet(StringComparer.Ordinal),
            AuthorizationServiceRoleExtensions.GetRolesWithDenyRulesIn(this, roleClosure).ToFrozenSet(StringComparer.Ordinal),
            kind == PrincipalKind.Person && AuthorizationServiceRoleExtensions.IsFullAdministratorIn(this, roleNames, roleClosure));
    }

    /// <summary>
    /// Compiles the policy of a principal holding only <paramref name="editedRole"/>, which replaces the custom role of
    /// the same name, or is added. Its error is the status the role would have once saved, or that the root of the graph
    /// is not loaded.
    /// </summary>
    public AuthorizationResult Preview(AuthorizationRole editedRole, PrincipalKind kind)
    {
        var name = editedRole.Name;
        var reason = GetNameError(name) ?? _unavailableRoles.GetValueOrDefault(name) ?? _customRolesError;
        if (reason is not null)
        {
            return new AuthorizationResult(AuthorizationPolicy.DenyAll, reason);
        }

        var index = IndexOfRole(name);
        var roles = index >= 0 ? _roles.SetItem(index, editedRole) : _roles.Add(editedRole);
        return Root is null ? GraphNotLoaded : new RoleCompiler(roles, _pathProvider, Root).Compile([name], kind);
    }

    private AuthorizationResult Compile(string[] roleNames, PrincipalKind kind)
    {
        foreach (var name in roleNames)
        {
            var reason = _unavailableRoles.GetValueOrDefault(name) ??
                (BuiltInRoles.IsBuiltIn(name) ? null : _customRolesError);
            if (reason is not null)
            {
                return new AuthorizationResult(AuthorizationPolicy.DenyAll, $"Role '{name}' is unavailable: {reason}");
            }
        }

        return _compiler?.Compile(roleNames, kind) ?? GraphNotLoaded;
    }

    private static readonly AuthorizationResult GraphNotLoaded =
        new(AuthorizationPolicy.DenyAll, AuthorizationService.GraphNotLoadedError);

    /// <summary>Gets the names the role named <paramref name="name"/>, compared ordinally, includes, or null when there is no such role.</summary>
    public IReadOnlyList<string>? TryGetIncludes(string name)
    {
        var index = IndexOfRole(name);
        return index >= 0 ? _roles[index].Includes : null;
    }

    /// <summary>Whether the role named <paramref name="name"/> has a deny rule of its own, or null when there is no such usable role.</summary>
    public bool? HasDenyRules(string name)
    {
        var index = IndexOfRole(name);
        return index >= 0 ? !_roles[index].Deny.IsDefaultOrEmpty : null;
    }

    /// <summary>Whether the usable role named <paramref name="name"/> denies administer, see <see cref="AuthorizationServiceRoleExtensions.DeniesAdminister"/>.</summary>
    public bool DeniesAdminister(string name)
    {
        var index = IndexOfRole(name);
        return index >= 0 && AuthorizationServiceRoleExtensions.DeniesAdminister(_roles[index]);
    }

    private int IndexOfRole(string name)
    {
        for (var index = 0; index < _roles.Length; index++)
        {
            if (string.Equals(_roles[index].Name, name, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return -1;
    }

    // Each usable role compiled on its own gives its status and is the policy of a principal holding only it.
    private void AddCustomRoleStatuses(
        List<KeyValuePair<string, Role>> customRoles,
        IReadOnlyDictionary<IInterceptorSubject, RegisteredSubject> knownSubjects,
        ImmutableArray<(Role, string?, string?)>.Builder roleStatuses)
    {
        var root = Root is null ? null : knownSubjects.GetValueOrDefault(Root);
        for (var i = 0; i < customRoles.Count; i++)
        {
            var (name, role) = customRoles[i];
            var result = GetPolicy([name], PrincipalKind.NonHuman);

            // A root that is not loaded yet is no error of the role.
            var error = result == GraphNotLoaded ? null : result.Error;
            var warning = error is null && root is not null
                ? PathPatternChecks.GetWarning(_roles[BuiltInRoles.All.Length + i], root, _pathProvider)
                : null;
            roleStatuses.Add((role, error, warning));
        }
    }

    // The built-in entries always work, so they get no status.
    private static List<KeyValuePair<string, Role>> GetRoles(Authorization authorization)
    {
        var roles = new List<KeyValuePair<string, Role>>();
        if (authorization.Roles is { } entries)
        {
            foreach (var entry in entries)
            {
                if (entry.Value is { IsBuiltIn: false })
                {
                    roles.Add(entry);
                }
            }
        }

        return roles;
    }

    /// <summary>
    /// Gets why <paramref name="name"/> cannot name a custom role, or null, see
    /// <see cref="AuthorizationService.GetRoleNameError"/>.
    /// </summary>
    public static string? GetNameError(string name)
    {
        if (NameRules.GetNameError(name, "role name") is { } nameError)
        {
            return nameError;
        }

        return BuiltInRoles.IsBuiltIn(name) ? $"The name '{name}' is reserved for a built-in role." : null;
    }

    private static AuthorizationRole ToAuthorizationRole(string name, Role role) =>
        new()
        {
            Name = name,
            Includes = role.Includes is { } includes ? [.. includes] : [],
            Allow = role.Allow is { } allow ? [.. allow] : [],
            Deny = role.Deny is { } deny ? [.. deny] : []
        };
}
