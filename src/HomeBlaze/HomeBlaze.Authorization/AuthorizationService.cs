using System.Reactive.Concurrency;
using HomeBlaze.Authorization.Internal;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Change;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Authorization;

/// <summary>
/// Compiles the <see cref="AuthorizationPolicy"/> of principals from the built-in roles, the custom roles of the single
/// <see cref="Authorization"/> subject in the graph, the <see cref="SystemRules"/> and <see cref="AuthorizationActions.All"/>,
/// and keeps <see cref="Authorization.Status"/>, <see cref="Role.Status"/> and <see cref="Role.Warning"/> current.
/// </summary>
/// <remarks>
/// Thread-safe. A policy, once returned, never changes: a change of an <see cref="Authorization"/>, a <see cref="Role"/>
/// or the root gives the next call a newly compiled one. Statuses are updated in the background after such a change.
/// </remarks>
public sealed class AuthorizationService : IDisposable
{
    /// <summary>The status of every <see cref="Authorization"/> and of their roles while several exist.</summary>
    internal const string SeveralAuthorizationsStatus =
        "Only one Authorization subject is allowed; remove the others. Custom roles are unavailable until then.";

    /// <summary>The error of every policy while the root of the graph is not loaded.</summary>
    internal const string GraphNotLoadedError = "The graph is not loaded yet.";

    private readonly ISubjectRegistry _registry;
    private readonly PathProviderBase _pathProvider = RulePathProvider.Instance;
    private readonly Func<IInterceptorSubject?> _rootProvider;
    private readonly ILogger<AuthorizationService>? _logger;
    private readonly IDisposable _subscription;
    private readonly GraphObserver _graphObserver;
    private readonly PathPatterns _pathPatterns;
    private readonly Lock _rebuildLock = new();

    // Incremented on every change of an Authorization or a Role; a snapshot of another version is rebuilt.
    private long _version;

    private AuthorizationSnapshot? _snapshot;

    // The version and root of the last snapshot that read the roles, 0 before the first; guarded by _rebuildLock.
    private long _builtVersion;
    private IInterceptorSubject? _builtRoot;

    private int _isRefreshScheduled;
    private volatile bool _isDisposed;

    /// <summary>
    /// Creates the service and starts observing the graph of <paramref name="context"/>.
    /// </summary>
    /// <param name="context">
    /// The context of the graph. Its registry finds the <see cref="Authorization"/> subjects; the service registers a
    /// lifecycle handler in it and observes its property changes.
    /// </param>
    /// <param name="rootProvider">
    /// Gets the root subject of the graph, at which path patterns start, or <c>null</c> while it is not loaded; every
    /// policy then denies everything. It is called on every request for policies or roles and by the background update of
    /// the statuses, so it must be thread-safe, must not block and must not call back into this service. When it returns
    /// another instance, the roles are compiled again and <see cref="PoliciesChanged"/> is raised. The change is noticed
    /// on the next request, or when a subject enters or leaves the graph of <paramref name="context"/> without a parent,
    /// so the provider must return a new root before that root enters the graph.
    /// </param>
    /// <param name="logger">Logs a failed background update of the statuses.</param>
    public AuthorizationService(
        IInterceptorSubjectContext context,
        Func<IInterceptorSubject?> rootProvider,
        ILogger<AuthorizationService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(rootProvider);

        _registry = context.GetService<ISubjectRegistry>();
        _rootProvider = rootProvider;
        _logger = logger;

        _graphObserver = new GraphObserver(this);
        context.AddService(_graphObserver);
        _pathPatterns = new PathPatterns(rootProvider, _pathProvider);
        _subscription = context
            .GetPropertyChangeObservable(ImmediateScheduler.Instance)
            .Subscribe(OnPropertyChanged);

        Invalidate();
    }

    /// <summary>Gets the path provider that path patterns of rules are parsed with and matched against.</summary>
    public PathProviderBase PathProvider => _pathProvider;

    /// <summary>
    /// Raised on the thread pool after the roles were compiled again because an <see cref="Authorization"/>, a
    /// <see cref="Role"/> or the root of the graph changed, so that <see cref="GetPolicy"/> may now give other results for the same names, for
    /// example to report that a role became known or unknown. Handlers must not throw; an exception is logged and skips the
    /// handlers after it.
    /// </summary>
    public event Action? PoliciesChanged;

    /// <summary>
    /// Gets the policy of a principal holding <paramref name="roleNames"/>, compiled with the built-in roles, the custom
    /// roles of the single <see cref="Authorization"/> subject, the system rules and the known actions. Results are cached
    /// per distinct set of names, ignoring order, until an <see cref="Authorization"/>, a <see cref="Role"/> or the root of
    /// the graph changes.
    /// </summary>
    /// <returns>
    /// The policy and no error, or <see cref="AuthorizationPolicy.DenyAll"/> and the reason when no name is given, a name is
    /// empty or unknown, a role does not compile, a named custom role cannot be used because of its name, a custom role is
    /// named while several <see cref="Authorization"/> subjects exist, or the root of the graph is not loaded.
    /// </returns>
    public AuthorizationResult GetPolicy(IReadOnlyCollection<string> roleNames)
    {
        ArgumentNullException.ThrowIfNull(roleNames);

        return GetSnapshot().GetPolicy(roleNames);
    }

    /// <summary>
    /// Gets the policy of a principal holding only <paramref name="editedRole"/>, compiled like <see cref="GetPolicy"/> with
    /// <paramref name="editedRole"/> in place of the saved custom role of the same name, or added when none
    /// is saved. Neither policies nor statuses change.
    /// </summary>
    /// <returns>
    /// The policy and no error, or <see cref="AuthorizationPolicy.DenyAll"/> and the status the role would have once saved:
    /// why its name cannot be used, why custom roles are unavailable, or why it does not compile; or that the root of the
    /// graph is not loaded.
    /// </returns>
    public AuthorizationResult PreviewPolicy(AuthorizationRole editedRole)
    {
        ArgumentNullException.ThrowIfNull(editedRole);

        return GetSnapshot().Preview(editedRole);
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
    /// Gets why a type name of a rule is invalid, checked as when a role is compiled, or null when it is valid.
    /// </summary>
    public string? ValidateTypeName(string typeName)
    {
        ArgumentNullException.ThrowIfNull(typeName);

        return _pathPatterns.ValidateTypeName(typeName);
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

        return _pathPatterns.GetWarnings(role);
    }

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
    /// A custom role whose rules do not compile is listed; its <see cref="Role.Status"/> and <see cref="GetPolicy"/> report the error.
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
    /// Gets the principals in the graph whose <see cref="IPrincipal.Roles"/> name <paramref name="roleName"/>, compared
    /// ordinally, whether the role exists or not.
    /// </summary>
    public IReadOnlyList<IPrincipal> GetPrincipalsNaming(string roleName)
    {
        ArgumentNullException.ThrowIfNull(roleName);

        return _registry.KnownSubjects.Keys
            .OfType<IPrincipal>()
            .Where(principal => principal.Roles.Contains(roleName, StringComparer.Ordinal))
            .ToArray();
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
        // The statuses this service writes are left out, so that writing them does not start another rebuild.
        var name = change.Property.Name;
        var isRoleChange = change.Property.Subject switch
        {
            Role => name is not (nameof(Role.Status) or nameof(Role.Warning)),
            Authorization => name is not nameof(Authorization.Status),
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

        // Cleared first, so that a change during the rebuild schedules another one. A full fence, so that the reads of the
        // rebuild cannot move before it and miss a change whose ScheduleRefresh still saw the flag set.
        Interlocked.Exchange(ref _isRefreshScheduled, 0);
        try
        {
            GetSnapshot();
        }
        catch (Exception exception)
        {
            _logger?.LogError(exception, "Could not update the statuses of the authorization and its roles.");
        }
    }

    private AuthorizationSnapshot GetSnapshot()
    {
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
            snapshot = BuildSnapshot(version, root);
            Interlocked.Exchange(ref _snapshot, snapshot);
            if (snapshot.Version == version)
            {
                if (_builtVersion != 0 && (_builtVersion != version || !ReferenceEquals(_builtRoot, root)))
                {
                    ThreadPool.UnsafeQueueUserWorkItem(static service => service.RaisePoliciesChanged(), this, preferLocal: false);
                }

                _builtVersion = version;
                _builtRoot = root;
            }
        }

        // Outside _rebuildLock: a write notifies observers synchronously, which must not wait for a rebuild.
        WriteStatuses();
        return snapshot;
    }

    // The caller holds _rebuildLock. The graph or a role list can change while it is read, by an editor or a reload, and
    // its enumeration then throws. Read once more, and when that fails as well, the custom roles are unavailable until the
    // next call, which reads them again because the snapshot is stale.
    private AuthorizationSnapshot BuildSnapshot(long version, IInterceptorSubject? root)
    {
        try
        {
            return AuthorizationSnapshot.Build(version, _registry.KnownSubjects, _pathProvider, root);
        }
        catch (InvalidOperationException)
        {
            // Changed while it was read; read again.
        }

        try
        {
            return AuthorizationSnapshot.Build(version, _registry.KnownSubjects, _pathProvider, root);
        }
        catch (InvalidOperationException exception)
        {
            _logger?.LogWarning(exception, "The roles changed while they were read; custom roles are unavailable until they are read again.");
            return AuthorizationSnapshot.CreateUnreadable(_pathProvider, root);
        }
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

    // Repeats until no newer snapshot was published while writing, so concurrent writers end with the latest statuses; no
    // lock, as a write notifies observers synchronously.
    private void WriteStatuses()
    {
        AuthorizationSnapshot snapshot;
        do
        {
            snapshot = Volatile.Read(ref _snapshot)!;
            foreach (var (authorization, status) in snapshot.AuthorizationStatuses)
            {
                authorization.Status = status;
            }

            foreach (var (role, status, warning) in snapshot.RoleStatuses)
            {
                role.Status = status;
                role.Warning = warning;
            }

            // Pairs with the Interlocked.Exchange publishing a snapshot: a writer of an older one sees the newer one or wrote before its publisher.
            Interlocked.MemoryBarrier();
        }
        while (!ReferenceEquals(snapshot, Volatile.Read(ref _snapshot)));
    }

    // After the registry, so that a rebuild started by a change finds the subject among the known subjects, or no longer.
    // The context has no way to remove a service, so Detach lets go of a disposed service while the observer stays.
    // A subject without a parent property may be the root, which the root provider is not asked for here: resolving it
    // can construct services while the lifecycle lock is held, so the refresh compares it on the thread pool.
    [RunsAfter(typeof(SubjectRegistry))]
    private sealed class GraphObserver(AuthorizationService service) : ILifecycleHandler
    {
        private AuthorizationService? _service = service;

        public void Detach() => Volatile.Write(ref _service, null);

        public void HandleLifecycleChange(SubjectLifecycleChange change)
        {
            if (change.Subject is Authorization or Role)
            {
                Volatile.Read(ref _service)?.Invalidate();
            }
            else if (change.Property is null)
            {
                Volatile.Read(ref _service)?.ScheduleRefresh();
            }
        }
    }
}
