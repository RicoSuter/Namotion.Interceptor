using System.Reactive.Concurrency;
using HomeBlaze.Authorization.Internal;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Change;

namespace HomeBlaze.Authorization;

/// <summary>
/// Compiles the <see cref="AuthorizationPolicy"/> of principals from the built-in roles, the custom roles of the single
/// <see cref="Authorization"/> subject in the graph, the <see cref="SystemRules"/> and <see cref="AuthorizationActions.All"/>,
/// and keeps <see cref="Authorization.Status"/>, <see cref="Role.Status"/>, <see cref="Role.Warning"/> and
/// <see cref="Role.UsedByAgents"/> current.
/// </summary>
/// <remarks>
/// Thread-safe. A policy, once returned, never changes: a change of an <see cref="Authorization"/> or a <see cref="Role"/>
/// gives the next call a newly compiled one. Statuses are updated in the background after such a change.
/// </remarks>
public sealed class AuthorizationService : IDisposable
{
    /// <summary>The error of every policy while the root of the graph is not loaded.</summary>
    internal const string GraphNotLoadedError = "The graph is not loaded yet.";

    private readonly ISubjectRegistry _registry;
    private readonly PathProviderBase _pathProvider;
    private readonly Func<IInterceptorSubject?> _rootProvider;
    private readonly ILogger<AuthorizationService>? _logger;
    private readonly IDisposable _subscription;
    private readonly PrincipalRoleNames _principals = new();
    private readonly PathPatterns _pathPatterns;

    private readonly Lock _rebuildLock = new();

    // Incremented on every change of an Authorization or a Role; a snapshot of another version is rebuilt.
    private long _version;

    // Incremented after a new snapshot is published and after a principal changed, see WriteStatuses.
    private long _statusVersion;

    private readonly GraphObserver _graphObserver;

    private AuthorizationSnapshot? _snapshot;

    private int _isRefreshScheduled;
    private volatile bool _isDisposed;

    /// <summary>
    /// Creates the service and starts observing the graph of <paramref name="context"/>.
    /// </summary>
    /// <param name="context">
    /// The context of the graph. Its registry finds the <see cref="Authorization"/> subjects; the service registers a
    /// lifecycle handler in it and observes its property changes.
    /// </param>
    /// <param name="pathProvider">
    /// The provider that path patterns in rules are parsed with and matched against. It must be the provider of the tools
    /// that show the graph to the principals, so that a pattern matches the paths a principal sees; it is given here
    /// because those tools are registered by another project, which supplies it.
    /// </param>
    /// <param name="rootProvider">
    /// Gets the root subject of the graph, at which path patterns start, or <c>null</c> while it is not loaded; every
    /// policy then denies everything. Called on every <see cref="GetPolicy(IReadOnlyCollection{string}, PrincipalKind)"/>
    /// and must be thread-safe. When it returns another instance, the roles are compiled again and
    /// <see cref="PoliciesChanged"/> is raised; the change is noticed on the next call, or when a subject enters or leaves
    /// the graph of <paramref name="context"/> without a parent, as a root does.
    /// </param>
    /// <param name="logger">Logs a failed background update of the statuses.</param>
    public AuthorizationService(
        IInterceptorSubjectContext context,
        PathProviderBase pathProvider,
        Func<IInterceptorSubject?> rootProvider,
        ILogger<AuthorizationService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(pathProvider);
        ArgumentNullException.ThrowIfNull(rootProvider);

        _registry = context.GetService<ISubjectRegistry>();
        _pathProvider = pathProvider;
        _rootProvider = rootProvider;
        _logger = logger;

        _graphObserver = new GraphObserver(Invalidate, ScheduleRefresh);
        context.AddService(_graphObserver);
        _pathPatterns = new PathPatterns(_registry, rootProvider, pathProvider, _graphObserver);
        _subscription = context
            .GetPropertyChangeObservable(ImmediateScheduler.Instance)
            .Subscribe(OnPropertyChanged);

        Invalidate();
    }

    /// <summary>
    /// Changes after every change of the graph that can change whether a subject is shown, see
    /// <see cref="AuthorizationPolicy.IsVisible(RegisteredSubject)"/>, or whether a member is readable, as a path pattern
    /// resolves differently: a subject attached or detached, a reference to a subject added or removed, a kept subject
    /// moved to another key or position, a property or attribute added or removed, and a value of metadata, which decides
    /// whether the paths spell an attribute of metadata. A decision about subjects or members made after reading it stays
    /// valid while it is unchanged; read it before the graph.
    /// </summary>
    public long GraphVersion => _graphObserver.GraphVersion;

    /// <summary>
    /// Raised on the thread pool after the roles were compiled again because an <see cref="Authorization"/>, a
    /// <see cref="Role"/> or the root of the graph changed, so that <see cref="GetPolicy(IReadOnlyCollection{string})"/> may now give other results for the same names, for
    /// example to report that a role became known or unknown. Handlers must not throw; an exception is logged and skips the
    /// handlers after it.
    /// </summary>
    public event Action? PoliciesChanged;

    /// <summary>
    /// Gets the policy of a principal holding <paramref name="roleNames"/>, compiled with the built-in roles, the custom
    /// roles of the single <see cref="Authorization"/> subject, the system rules of agents and MCP clients (<see cref="PrincipalKind.NonHuman"/>) and the known actions. Results are cached
    /// per distinct set of names, ignoring order, until an <see cref="Authorization"/>, a <see cref="Role"/> or the root of
    /// the graph changes.
    /// </summary>
    /// <returns>
    /// The policy and no error, or <see cref="AuthorizationPolicy.DenyAll"/> and the reason when no name is given, a name is
    /// empty or unknown, a role does not compile, a named custom role cannot be used because of its name, a custom role is
    /// named while several <see cref="Authorization"/> subjects exist, or the root of the graph is not loaded.
    /// </returns>
    public AuthorizationResult GetPolicy(IReadOnlyCollection<string> roleNames) => GetPolicy(roleNames, PrincipalKind.NonHuman);

    /// <summary>
    /// Gets the policy of a principal of <paramref name="kind"/> holding <paramref name="roleNames"/>, compiled with the
    /// system rules of that kind, see <see cref="SystemRules.For"/>; otherwise as <see cref="GetPolicy(IReadOnlyCollection{string})"/>.
    /// </summary>
    public AuthorizationResult GetPolicy(IReadOnlyCollection<string> roleNames, PrincipalKind kind)
    {
        ArgumentNullException.ThrowIfNull(roleNames);

        return GetSnapshot().GetPolicy(roleNames, kind);
    }

    /// <summary>
    /// Gets the policy of a principal of <paramref name="kind"/> holding only <paramref name="editedRole"/>, compiled like
    /// <see cref="GetPolicy(IReadOnlyCollection{string}, PrincipalKind)"/>, with <paramref name="editedRole"/> in place of
    /// the saved custom role of the same name, or added when none is saved. Neither policies nor statuses change.
    /// </summary>
    /// <returns>
    /// The policy and no error, or <see cref="AuthorizationPolicy.DenyAll"/> and the status the role would have once saved:
    /// why its name cannot be used, why custom roles are unavailable, or why it does not compile; or that the root of the
    /// graph is not loaded.
    /// </returns>
    public AuthorizationResult PreviewPolicy(AuthorizationRole editedRole, PrincipalKind kind)
    {
        ArgumentNullException.ThrowIfNull(editedRole);

        return GetSnapshot().Preview(editedRole, kind);
    }

    /// <summary>
    /// Gets why a path pattern of a rule is invalid, checked as when a role is compiled, or null when it is valid.
    /// </summary>
    public string? ValidatePathPattern(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);

        return _pathPatterns.Validate(pattern);
    }

    /// <summary>
    /// Gets why a valid path pattern without a wildcard likely does not do what it says, or null: it names a subject that
    /// is an entry of a folder or collection, which has no member of its own, so the pattern matches nothing. The same
    /// check gives <see cref="Role.Warning"/>; it reads the current graph, so the answer changes when the graph does.
    /// </summary>
    public string? GetPathPatternWarning(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);

        return _pathPatterns.GetWarning(pattern);
    }

    /// <summary>
    /// Gets why a valid path pattern of a deny rule, without a wildcard, likely denies less than it says, or null: it names
    /// a property that holds subjects, such as a reference to a device, so it denies that property alone, and the members
    /// of the subjects below it keep their access when reached by their own paths. It reads the current graph, so the
    /// answer changes when the graph does.
    /// </summary>
    public string? GetDenyPatternWarning(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);

        return _pathPatterns.GetDenyWarning(pattern);
    }

    /// <summary>
    /// Gets the warnings of the path patterns of <paramref name="role"/>, see <see cref="GetPathPatternWarning"/>, each
    /// once and worded as <see cref="Role.Warning"/> once the role is saved, or null.
    /// </summary>
    public string? GetPathPatternWarnings(AuthorizationRole role)
    {
        ArgumentNullException.ThrowIfNull(role);

        return PathPatternChecks.JoinWarnings(role, GetPathPatternWarning);
    }

    /// <summary>
    /// Gets whether a deny rule matches at least one existing member of the known subjects for an action that applies to
    /// it, as <see cref="DenyRuleMatcher"/> tells, or null when the rule does not compile. A rule that matches none can
    /// still deny the first write of metadata, whose member that write adds, see <see cref="MetadataAuthorization"/>. The
    /// answer is cached per rule, compared by value, until the graph changes.
    /// </summary>
    public bool? DenyRuleMatchesAnyMember(PermissionRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);

        return _pathPatterns.DenyRuleMatchesAnyMember(rule);
    }

    /// <summary>
    /// Creates the matcher of a deny rule, see <see cref="DenyRuleMatcher.Create"/>, with the path provider and the root of
    /// the graph that policies are compiled with, or null when the rule does not compile or the root is not loaded.
    /// </summary>
    public DenyRuleMatcher? CreateDenyRuleMatcher(PermissionRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);

        return _rootProvider() is { } root ? DenyRuleMatcher.Create(rule, _pathProvider, root) : null;
    }

    /// <summary>
    /// The provider that path patterns in rules are parsed with and matched against, so that a user interface can show
    /// the paths of members as rules match them.
    /// </summary>
    public PathProviderBase PathProvider => _pathProvider;

    /// <summary>
    /// Gets why <paramref name="name"/> cannot name a custom role, or null: it breaks the <see cref="NameRules"/> or is the
    /// name of a built-in role. Uniqueness among the custom roles is not checked.
    /// </summary>
    public static string? GetRoleNameError(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return AuthorizationSnapshot.GetNameError(name);
    }

    /// <summary>
    /// Gets the names of the built-in roles, followed by those of the custom roles that names resolve to, ordered by name.
    /// A custom role whose rules do not compile is listed; its <see cref="Role.Status"/> and <see cref="GetPolicy(IReadOnlyCollection{string})"/> report the error.
    /// The same instance is returned until the roles are compiled again, so that a caller can tell whether they were.
    /// </summary>
    public IReadOnlyList<string> GetRoleNames() => GetSnapshot().RoleNames;

    /// <summary>
    /// Gets the custom roles that exist but cannot be used, by name, with the reason: a name that breaks the
    /// <see cref="NameRules"/>, or any custom role while several <see cref="Authorization"/> subjects exist. A custom role
    /// named like a built-in role is not listed, as the name means the built-in role.
    /// </summary>
    public IReadOnlyDictionary<string, string> GetUnavailableRoles() => GetSnapshot().UnavailableRoles;

    /// <summary>
    /// Records the role names of a principal, such as an agent, for <see cref="Role.UsedByAgents"/>, which counts the
    /// principals naming a role. The principal is compared by reference; <c>null</c> names remove it.
    /// </summary>
    public void SetPrincipalRoles(object principal, IReadOnlyCollection<string>? roleNames)
    {
        ArgumentNullException.ThrowIfNull(principal);

        _principals.Set(principal, roleNames);
        Interlocked.Increment(ref _statusVersion);
        GetSnapshot(out var hasWrittenStatuses);
        if (!hasWrittenStatuses)
        {
            WriteStatuses();
        }
    }

    /// <summary>
    /// Stops observing the graph. Policies already returned stay valid.
    /// </summary>
    public void Dispose()
    {
        _isDisposed = true;
        _subscription.Dispose();
        _graphObserver.Detach();
    }

    private void OnPropertyChanged(SubjectPropertyChange change)
    {
        _graphObserver.OnPropertyChanged(change);
        var name = change.Property.Name;

        // The statuses this service writes are left out, so that writing them does not start another rebuild, and so are
        // the users, which no policy reads.
        var isRoleChange = change.Property.Subject switch
        {
            Role => name is not (nameof(Role.Status) or nameof(Role.Warning) or nameof(Role.UsedByAgents)),
            Authorization => name is not (nameof(Authorization.Status) or nameof(Authorization.Users)),
            _ => false
        };

        if (isRoleChange)
        {
            Invalidate();
        }
    }

    private void Invalidate()
    {
        if (_isDisposed)
        {
            return;
        }

        Interlocked.Increment(ref _version);
        ScheduleRefresh();
    }

    private void ScheduleRefresh()
    {
        if (!_isDisposed && Interlocked.Exchange(ref _isRefreshScheduled, 1) == 0)
        {
            ThreadPool.UnsafeQueueUserWorkItem(static service => service.Refresh(), this, preferLocal: false);
        }
    }

    private void Refresh()
    {
        if (_isDisposed)
        {
            return;
        }

        // Cleared first, so that a change during the rebuild schedules another one.
        Volatile.Write(ref _isRefreshScheduled, 0);
        try
        {
            GetSnapshot();
        }
        catch (Exception exception)
        {
            _logger?.LogError(exception, "Could not update the statuses of the authorization and its roles.");
        }
    }

    internal AuthorizationSnapshot GetSnapshot() => GetSnapshot(out _);

    // hasWrittenStatuses tells whether this call built a snapshot, and so wrote the statuses after publishing it.
    private AuthorizationSnapshot GetSnapshot(out bool hasWrittenStatuses)
    {
        hasWrittenStatuses = false;
        var version = Volatile.Read(ref _version);
        var root = _rootProvider();
        var snapshot = Volatile.Read(ref _snapshot);
        if (snapshot?.IsCurrent(version, root) == true)
        {
            return snapshot;
        }

        lock (_rebuildLock)
        {
            version = Volatile.Read(ref _version);
            root = _rootProvider();
            snapshot = _snapshot;
            if (snapshot?.IsCurrent(version, root) == true)
            {
                return snapshot;
            }

            // Built from the version read before the graph, so a change while building leaves it stale.
            var isFirst = snapshot is null;
            snapshot = AuthorizationSnapshot.Build(version, _registry.KnownSubjects, _pathProvider, root);
            Volatile.Write(ref _snapshot, snapshot);
            Interlocked.Increment(ref _statusVersion);
            if (!isFirst)
            {
                ThreadPool.UnsafeQueueUserWorkItem(static service => service.RaisePoliciesChanged(), this, preferLocal: false);
            }
        }

        // Outside the lock: a write notifies observers synchronously, which must not wait for a rebuild.
        WriteStatuses();
        hasWrittenStatuses = true;
        return snapshot;
    }

    private void RaisePoliciesChanged()
    {
        if (_isDisposed)
        {
            return;
        }

        try
        {
            PoliciesChanged?.Invoke();
        }
        catch (Exception exception)
        {
            _logger?.LogError(exception, "A handler of changed authorization policies failed.");
        }
    }

    // Repeats until no snapshot was published and no principal changed while writing, so concurrent writers end with
    // the statuses of the latest snapshot and principals.
    private void WriteStatuses()
    {
        long statusVersion;
        do
        {
            statusVersion = Volatile.Read(ref _statusVersion);
            var snapshot = Volatile.Read(ref _snapshot)!;
            var counts = _principals.CountPerName();

            foreach (var (authorization, status) in snapshot.AuthorizationStatuses)
            {
                authorization.Status = status;
            }

            foreach (var (role, name, status, warning) in snapshot.RoleStatuses)
            {
                role.Status = status;
                role.Warning = warning;
                role.UsedByAgents = counts.GetValueOrDefault(name);
            }
        }
        while (statusVersion != Volatile.Read(ref _statusVersion));
    }
}
