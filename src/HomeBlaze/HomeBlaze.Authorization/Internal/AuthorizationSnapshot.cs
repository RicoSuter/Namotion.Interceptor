using System.Collections.Concurrent;
using System.Collections.Immutable;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;

namespace HomeBlaze.Authorization.Internal;

/// <summary>
/// The roles of the graph at one version, with the policies compiled from them and the statuses they give the
/// <see cref="Authorization"/> and <see cref="Role"/> subjects. Immutable apart from the cache of policies, which is
/// thread-safe.
/// </summary>
internal sealed class AuthorizationSnapshot
{
    private readonly PathProviderBase _pathProvider;
    private readonly ImmutableArray<AuthorizationRole> _roles;
    private readonly Dictionary<string, string> _unavailableRoles;
    private readonly string? _customRolesError;
    private readonly ConcurrentDictionary<RoleNameSet, AuthorizationResult> _policies = new();

    // Null while the root of the graph is not loaded.
    private readonly RoleCompiler? _compiler;

    // The error of each role with a rule the application refuses, see RuleChecks; null when there is none.
    private readonly Dictionary<string, string>? _ruleErrors;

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
        _ruleErrors = RuleChecks.GetErrors(roles);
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

    /// <summary>The status and warning of each <see cref="Role"/> subject, with its name.</summary>
    public ImmutableArray<(Role Role, string Name, string? Status, string? Warning)> RoleStatuses { get; private set; } = [];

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
        var roleStatuses = ImmutableArray.CreateBuilder<(Role, string, string?, string?)>();
        var unavailableRoles = new Dictionary<string, string>(StringComparer.Ordinal);
        var customRoles = new List<KeyValuePair<string, Role>>();
        string? customRolesError = null;

        if (authorizations.Count > 1)
        {
            customRolesError = AuthorizationService.SeveralAuthorizationsStatus;
            foreach (var authorization in authorizations)
            {
                authorizationStatuses.Add((authorization, customRolesError));
                foreach (var (name, role) in GetRoles(authorization))
                {
                    roleStatuses.Add((role, name, customRolesError, null));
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
            foreach (var entry in GetRoles(authorizations[0]))
            {
                var nameError = GetNameError(entry.Key);
                if (nameError is null)
                {
                    customRoles.Add(entry);
                    continue;
                }

                roleStatuses.Add((entry.Value, entry.Key, nameError, null));
                if (!BuiltInRoles.IsBuiltIn(entry.Key))
                {
                    unavailableRoles.TryAdd(entry.Key, nameError);
                }
            }
        }

        customRoles.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.Key, right.Key));

        var allRoles = ImmutableArray.CreateBuilder<AuthorizationRole>(BuiltInRoles.All.Length + customRoles.Count);
        allRoles.AddRange(BuiltInRoles.All);
        foreach (var (name, role) in customRoles)
        {
            allRoles.Add(ToAuthorizationRole(name, role));
        }

        var snapshot = new AuthorizationSnapshot(version, pathProvider, allRoles.MoveToImmutable(), unavailableRoles, customRolesError, root);

        snapshot.AddCustomRoleStatuses(customRoles, knownSubjects, roleStatuses);
        snapshot.AuthorizationStatuses = authorizationStatuses.ToImmutable();
        snapshot.RoleStatuses = roleStatuses.ToImmutable();
        return snapshot;
    }

    /// <summary>The version of a snapshot that could not read the roles, which no version of the graph has.</summary>
    public const long UnreadableVersion = -1;

    /// <summary>
    /// Creates a snapshot of the built-in roles for when the roles of the graph could not be read: every custom role is
    /// unavailable, and no status is written. Its version is <see cref="UnreadableVersion"/>, so it is always stale.
    /// </summary>
    public static AuthorizationSnapshot CreateUnreadable(PathProviderBase pathProvider, IInterceptorSubject? root) =>
        new(UnreadableVersion, pathProvider, BuiltInRoles.All, new Dictionary<string, string>(StringComparer.Ordinal),
            "The roles changed while they were read; try again.", root);

    /// <summary>Gets the cached or newly compiled policy of a principal holding the role names.</summary>
    public AuthorizationResult GetPolicy(IReadOnlyCollection<string> roleNames)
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

        if (_policies.TryGetValue(key, out var cached))
        {
            return cached;
        }

        return _policies.GetOrAdd(key, Compile(key.Names));
    }

    /// <summary>
    /// Compiles the policy of a principal holding only <paramref name="editedRole"/>, which replaces the custom role of
    /// the same name, or is added. Its error is the status the role would have once saved, or that the root of the graph
    /// is not loaded.
    /// </summary>
    public AuthorizationResult Preview(AuthorizationRole editedRole)
    {
        var name = editedRole.Name;
        var reason = GetNameError(name) ?? _unavailableRoles.GetValueOrDefault(name) ?? _customRolesError;
        if (reason is not null)
        {
            return new AuthorizationResult(AuthorizationPolicy.DenyAll, reason);
        }

        var index = IndexOfRole(name);
        var roles = index >= 0 ? _roles.SetItem(index, editedRole) : _roles.Add(editedRole);
        return Compile(
            roles, [name], RuleChecks.GetErrors(roles), Root is null ? null : new RoleCompiler(roles, _pathProvider, Root));
    }

    /// <summary>
    /// Gets why the role named <paramref name="name"/> cannot be used when <paramref name="customRoles"/> are the custom
    /// roles, or null: its name, or why it does not compile with the roles it includes. No other role matters.
    /// </summary>
    public static string? GetRoleError(string name, IReadOnlyDictionary<string, Role> customRoles, PathProviderBase pathProvider)
    {
        if (GetNameError(name) is { } nameError)
        {
            return nameError;
        }

        ImmutableArray<AuthorizationRole> roles =
        [
            .. BuiltInRoles.All,
            .. customRoles
                .Where(static entry => entry.Value is not null && GetNameError(entry.Key) is null)
                .Select(static entry => ToAuthorizationRole(entry.Key, entry.Value))
        ];
        return Compile(roles, [name], RuleChecks.GetErrors(roles), new RoleCompiler(roles, pathProvider, RoleCompiler.ValidationRoot)).Error;
    }

    private static readonly AuthorizationResult GraphNotLoaded =
        new(AuthorizationPolicy.DenyAll, AuthorizationService.GraphNotLoadedError);

    private AuthorizationResult Compile(string[] roleNames)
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

        return Compile(_roles, roleNames, _ruleErrors, _compiler);
    }

    private static AuthorizationResult Compile(
        ImmutableArray<AuthorizationRole> roles,
        string[] roleNames,
        Dictionary<string, string>? ruleErrors,
        RoleCompiler? compiler)
    {
        if (ruleErrors is not null && RuleChecks.FindError(roleNames, roles, ruleErrors) is { } ruleError)
        {
            return new AuthorizationResult(AuthorizationPolicy.DenyAll, ruleError);
        }

        return compiler?.Compile(roleNames) ?? GraphNotLoaded;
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
        ImmutableArray<(Role, string, string?, string?)>.Builder roleStatuses)
    {
        var root = Root is null ? null : knownSubjects.GetValueOrDefault(Root);
        for (var i = 0; i < customRoles.Count; i++)
        {
            var (name, role) = customRoles[i];
            var result = GetPolicy([name]);

            // A root that is not loaded yet is no error of the role.
            var error = result == GraphNotLoaded ? null : result.Error;
            var warning = error is null && root is not null
                ? PathPatternChecks.GetWarning(_roles[BuiltInRoles.All.Length + i], root, _pathProvider)
                : null;
            roleStatuses.Add((role, name, error, warning));
        }
    }

    private static List<KeyValuePair<string, Role>> GetRoles(Authorization authorization)
    {
        var roles = new List<KeyValuePair<string, Role>>();
        if (authorization.Roles is { } entries)
        {
            foreach (var entry in entries)
            {
                if (entry.Value is not null)
                {
                    roles.Add(entry);
                }
            }
        }

        return roles;
    }

    /// <summary>Gets why <paramref name="name"/> cannot name a custom role, or null.</summary>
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
