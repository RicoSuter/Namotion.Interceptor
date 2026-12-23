using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using HomeBlaze.Abstractions;
using HomeBlaze.Authorization.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Interceptors;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Attributes;
using Namotion.Interceptor.Registry.Paths;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Derived;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Services;

/// <summary>
/// Thread-safe service that resolves subjects from paths and builds paths from subjects.
/// Supports canonical notation (/Items[0]/Name) and route notation (/Items/0/Name).
/// Implements lifecycle handling to invalidate caches when subjects are attached or detached, when a kept subject moves
/// to another position or key, and when a property is added at run time.
/// </summary>
// After the registry, so that a change has reached the parents and children it reads when the caches are invalidated.
[RunsAfter(typeof(SubjectRegistry))]
public class SubjectPathResolver : ILifecycleHandler, IPropertyLifecycleHandler, IChildIndexHandler, ISubjectPathResolver
{
    /// <summary>The character between the segments of a path, in both <see cref="PathStyle"/> values.</summary>
    public const char Separator = '/';

    // Also ends the walk in a cycle of parents.
    private const int MaximumRecordedAncestors = 64;

    private readonly IInterceptorSubjectContext _context;
    private readonly Func<IInterceptorSubject?> _getRoot;
    private ISubjectRegistry? _registry;

    // Subject → canonical paths cache (with leading /) and the route of the first caller with a recorder, see
    // GetStructureVersion for the version.
    private readonly ConcurrentDictionary<IInterceptorSubject, (long Version, IReadOnlyList<string> Paths, RecordedRoute? Route)> _canonicalPathsCache = new(ReferenceEqualityComparer.Instance);

    // (path, style) → Subject resolve cache (absolute paths only) with the members the path reads through and the route
    // of the first caller with a recorder, see GetStructureVersion for the version.
    private readonly ConcurrentDictionary<(string Path, PathStyle Style), (long Version, IInterceptorSubject? Subject, RegisteredSubjectProperty[] Members, RecordedRoute? Route)> _resolveCache = new();

    // In a context of its own, so that a change of the version tells only the components that read it and not the
    // observers of the graph's changes, such as connectors and the history. A derived getter depends on the route of
    // its resolutions instead, see ReadPathsVersion.
    private readonly SubjectPathsVersion _pathsVersion = new(InterceptorSubjectContext.Create()
        .WithEqualityCheck()
        .WithPropertyChangeSubscriptions()
        .WithReadPropertyRecorder());
    private long _pathsVersionValue;

    private readonly DerivedRouteRecorder _derivedRouteRecorder;

    /// <param name="context">
    /// The context of the graph, whose registry gives the parents of subjects and the version of the caches.
    /// </param>
    /// <param name="getRoot">
    /// Resolves the current graph root. A delegate rather than the RootManager itself, because
    /// RootManager needs this resolver registered in the context before it loads the graph, and taking
    /// RootManager here would make that a constructor cycle. Nothing is read from it until a path is
    /// actually resolved.
    /// </param>
    public SubjectPathResolver(IInterceptorSubjectContext context, Func<IInterceptorSubject?> getRoot)
    {
        _context = context;
        _getRoot = getRoot;
        _derivedRouteRecorder = new DerivedRouteRecorder(_pathsVersion);
    }

    // Looked up on first use, so that the registry may be added to the context after this resolver.
    private ISubjectRegistry? Registry => _registry ??= _context.TryGetService<ISubjectRegistry>();

    /// <summary>
    /// Resolves a subject from a path for a viewer: null unless the viewer may read every member the path reads through,
    /// such as a reference, a collection or the member of a parent that <c>..</c> goes up through, and is shown the subject
    /// that <c>..</c> leads to. Reports the graph route of the resolution to <paramref name="recorder"/> unless it is null,
    /// also for a result served from the cache.
    /// </summary>
    /// <param name="path">The path to resolve. Prefix determines resolution mode:
    /// "/" = absolute from root, "./" = relative explicit, "../" = parent navigation,
    /// no prefix = relative to relativeTo (falls back to root if null).</param>
    /// <param name="style">Path style (Canonical or Route).</param>
    /// <param name="relativeTo">Base subject for relative paths.</param>
    /// <param name="permissions">The permissions of the viewer; <see cref="FixedPermissions.Unrestricted"/> for a resolution that no viewer sees.</param>
    /// <param name="recorder">Receives the graph route of the resolution, or null.</param>
    /// <returns>The resolved subject, or null if not found or not readable through the path.</returns>
    public IInterceptorSubject? ResolveSubject(
        string path,
        PathStyle style,
        IInterceptorSubject? relativeTo,
        IUserPermissions permissions,
        ISubjectPathRecorder? recorder = null)
    {
        var root = _getRoot();
        recorder = ReadPathsVersion(recorder);

        if (string.IsNullOrEmpty(path))
        {
            var baseSubject = relativeTo ?? root;
            if (baseSubject == null)
                recorder?.MarkUnbounded();

            return baseSubject;
        }

        // "/" alone = root
        if (path == "/")
        {
            if (root == null)
                recorder?.MarkUnbounded();

            return root;
        }

        // Absolute path: /...
        if (path.StartsWith("/"))
        {
            if (root == null)
            {
                recorder?.MarkUnbounded();
                return null;
            }

            // Looked up first, so that a hit allocates nothing: every render asks for the same paths again. The entry is
            // computed for no viewer and keeps the members the path reads through, which are checked for the viewer. An
            // entry computed without a recorder has no route to replay.
            var key = (path, style);
            var registry = Registry;
            var isCached = _resolveCache.TryGetValue(key, out var cached) && (recorder is null || cached.Route is not null);

            // For a derived getter, replayed before the version is compared: a change that the comparison misses then
            // changes what the getter recorded, which computes it again. On a mismatch the walk records its route as well,
            // which only adds dependencies; another recorder is told the route of the result only.
            var isDerived = ReferenceEquals(recorder, _derivedRouteRecorder);
            if (isCached && isDerived)
                cached.Route!.Replay(_derivedRouteRecorder);

            var version = GetStructureVersion(registry);
            var isCurrent = isCached && cached.Version == version;
            if (!isCurrent)
            {
                var members = new List<RegisteredSubjectProperty>();
                IInterceptorSubject? resolved;
                RecordedRoute? route = null;
                if (recorder is null)
                {
                    resolved = ResolveInternal(registry, root, path[1..], style, FixedPermissions.Unrestricted, members, recorder: null);
                }
                else
                {
                    var buffer = RouteBuffer.Take();
                    resolved = ResolveInternal(registry, root, path[1..], style, FixedPermissions.Unrestricted, members, buffer);
                    route = buffer.ToRoute(cached.Route);
                    RouteBuffer.Return(buffer);
                }

                cached = (version, resolved, members.ToArray(), route);
                _resolveCache[key] = cached;
            }

            if (recorder is not null && !(isCurrent && isDerived))
                cached.Route!.Replay(recorder);

            foreach (var member in cached.Members)
            {
                if (!CanRead(member, permissions))
                    return null;
            }

            return cached.Subject;
        }

        // Whether a viewer reaches the start of a relative path is decided by its ancestors, which are not on the route.
        if (relativeTo is not null && permissions is not FixedPermissions && ReferenceEquals(recorder, _derivedRouteRecorder))
            RecordAncestors(relativeTo);

        // Explicit relative: ./...
        if (path.StartsWith("./"))
        {
            var baseSubject = relativeTo ?? root;
            if (baseSubject == null)
            {
                recorder?.MarkUnbounded();
                return null;
            }

            return ResolveInternal(Registry, baseSubject, path[2..], style, permissions, members: null, recorder);
        }

        // Parent navigation: ../... or ".." alone
        if (path.StartsWith("../") || path == "..")
        {
            // Without a subject to start at, the result is null whatever the graph is, so the route is empty.
            var current = relativeTo;
            if (current == null)
                return null;

            var registry = Registry;
            var remaining = path;
            while (remaining.StartsWith("../") || remaining == "..")
            {
                var consumed = remaining.StartsWith("../") ? 3 : 2;
                remaining = remaining[consumed..];
                var registered = registry?.TryGetRegisteredSubject(current);
                if (registered == null)
                {
                    recorder?.MarkUnbounded();
                    return null;
                }

                // Ambiguous with several parents.
                var parents = registered.Parents;
                recorder?.AddParentStep(current, parents);
                if (parents.Length != 1)
                    return null;

                if (!CanRead(parents[0].Property, permissions))
                    return null;

                current = parents[0].Property.Subject;
            }

            // The members below are checked on the way down, which shows each subject they lead to only when this one is shown.
            if (!permissions.CanRead(current))
            {
                // Asked again as CanRead does for a member.
                _ = PathsVersion;
                if (!permissions.CanRead(current))
                    return null;
            }

            if (string.IsNullOrEmpty(remaining))
                return current;

            return ResolveInternal(registry, current, remaining, style, permissions, members: null, recorder);
        }

        // No prefix = relative implicit
        {
            var baseSubject = relativeTo ?? root;
            if (baseSubject == null)
            {
                recorder?.MarkUnbounded();
                return null;
            }

            return ResolveInternal(Registry, baseSubject, path, style, permissions, members: null, recorder);
        }
    }

    /// <inheritdoc />
    IInterceptorSubject? ISubjectPathResolver.ResolveSubject(string path, PathStyle style, IInterceptorSubject? relativeTo) =>
        ResolveSubject(path, style, relativeTo, FixedPermissions.Unrestricted);

    /// <summary>
    /// Gets all paths to the subject (subject can have multiple parents).
    /// </summary>
    public IReadOnlyList<string> GetPaths(
        IInterceptorSubject subject,
        PathStyle style) => GetPathsCore(subject, style, recorder: null);

    /// <summary>
    /// Gets all paths to the subject as <see cref="GetPaths(IInterceptorSubject, PathStyle)"/> does and reports the graph
    /// route of the paths to <paramref name="recorder"/> unless it is null, also for paths served from the cache: a parent
    /// step of the subject, then the properties that hold the subject and its ancestors.
    /// </summary>
    public IReadOnlyList<string> GetPaths(
        IInterceptorSubject subject,
        PathStyle style,
        ISubjectPathRecorder? recorder) => GetPathsCore(subject, style, recorder);

    private IReadOnlyList<string> GetPathsCore(
        IInterceptorSubject subject,
        PathStyle style,
        ISubjectPathRecorder? recorder)
    {
        recorder = ReadPathsVersion(recorder);
        var root = _getRoot();
        var registry = Registry;
        var isCached = _canonicalPathsCache.TryGetValue(subject, out var cached) && (recorder is null || cached.Route is not null);

        // For a derived getter, replayed before the version is compared, see ResolveSubject.
        var isDerived = ReferenceEquals(recorder, _derivedRouteRecorder);
        if (isCached && isDerived)
            cached.Route!.Replay(_derivedRouteRecorder);

        var version = GetStructureVersion(registry);
        var isCurrent = isCached && cached.Version == version;
        if (!isCurrent)
        {
            if (recorder is null)
            {
                cached = (version, ComputeCanonicalPaths(subject, root, registry, null), null);
            }
            else
            {
                var buffer = RouteBuffer.Take();
                var paths = ComputeCanonicalPaths(subject, root, registry, buffer);
                cached = (version, paths, buffer.ToRoute(cached.Route));
                RouteBuffer.Return(buffer);
            }

            _canonicalPathsCache[subject] = cached;
        }

        if (recorder is not null && !(isCurrent && isDerived))
            cached.Route!.Replay(recorder);

        var canonicalPaths = cached.Paths;

        if (style == PathStyle.Canonical)
            return canonicalPaths;

        // Convert canonical to route
        if (canonicalPaths.Count == 0)
            return Array.Empty<string>();

        var routePaths = new string[canonicalPaths.Count];
        for (var i = 0; i < canonicalPaths.Count; i++)
        {
            routePaths[i] = CanonicalToRoute(canonicalPaths[i]);
        }
        return routePaths;
    }

    /// <summary>
    /// Gets the first path to the subject.
    /// </summary>
    public string? GetPath(
        IInterceptorSubject subject,
        PathStyle style) => GetPath(GetPathsCore(subject, style, recorder: null));

    /// <summary>
    /// Gets the first path to the subject and reports the graph route of its paths to <paramref name="recorder"/> unless it
    /// is null, see <see cref="GetPaths(IInterceptorSubject, PathStyle, ISubjectPathRecorder?)"/>.
    /// </summary>
    public string? GetPath(
        IInterceptorSubject subject,
        PathStyle style,
        ISubjectPathRecorder? recorder) => GetPath(GetPathsCore(subject, style, recorder));

    private static string? GetPath(IReadOnlyList<string> paths) => paths.Count > 0 ? paths[0] : null;

    /// <summary>
    /// Invalidates caches when subject graph changes and changes <see cref="PathsVersion"/>.
    /// </summary>
    public void HandleLifecycleChange(SubjectLifecycleChange change) => InvalidatePaths();

    // A property added to a subject at run time changes what a path resolves to, also a path that resolved through
    // [InlinePaths] before. Every other property is attached with its subject, which invalidates the paths already.
    void IPropertyLifecycleHandler.AttachProperty(SubjectPropertyLifecycleChange change)
    {
        if (change.Property.Metadata.IsDynamic)
        {
            InvalidatePaths();
        }
    }

    // A detached property is followed by the change of its subject, which invalidates the paths after it.
    void IPropertyLifecycleHandler.DetachProperty(SubjectPropertyLifecycleChange change)
    {
    }

    // A move attaches and detaches nothing, so this is the only change it makes.
    void IChildIndexHandler.HandleChildIndexChanges(PropertyReference property, ReadOnlySpan<SubjectChild> children)
    {
        InvalidatePaths();
    }

    // Returns the recorder to resolve with. A caller without a recorder while a read observer is set, which only derived
    // property recording sets (PropertyAccessObservation is no extension point), records the route instead of the
    // version, see DerivedRouteRecorder, so that the getter does not compute again on every structure change in the
    // graph. Every other caller reads the version: an absolute path is cached, the root is not a property and a parent
    // is found in the registry, so a resolution may read no property of the graph, and this read is what a caller that
    // tracks its reads, such as a component, depends on.
    private ISubjectPathRecorder? ReadPathsVersion(ISubjectPathRecorder? recorder)
    {
        if (recorder is null && PropertyAccessObservation.ReadObserver is not null)
            return _derivedRouteRecorder;

        _ = _pathsVersion.Value;
        return recorder;
    }

    // The clear only lets detached subjects be collected; the registry's version keeps the entries current, see
    // GetStructureVersion. Published last, so that a component that renders again on the new version computes its paths
    // again. The navigation tree follows the structure only through this bump, see Docs/architecture/design/navigation.md.
    private void InvalidatePaths()
    {
        var version = Interlocked.Increment(ref _pathsVersionValue);
        _canonicalPathsCache.Clear();
        _resolveCache.Clear();
        _pathsVersion.Value = version;
    }

    // A cache entry carries the registry's version read before it was computed and is served only while that version is
    // current, so an entry computed before or during a change carries a version from before the change ended and is
    // never served after it, whenever it was added, also when this resolver is not registered as a lifecycle handler.
    private static long GetStructureVersion(ISubjectRegistry? registry) => registry?.StructureVersion ?? 0;

    /// <summary>
    /// Gets a number that changes whenever the paths of subjects may have changed. Reading it in a render makes the
    /// component render again when the paths change, also when it keeps what it resolved instead of resolving again.
    /// </summary>
    public long PathsVersion => _pathsVersion.Value;

    /// <summary>
    /// Whether the permissions read the member. A caller that is refused, such as a derived getter or a render, depends on
    /// <see cref="PathsVersion"/> from then on, because what ends a refusal, such as other policies, may be nothing it read.
    /// </summary>
    public bool CanRead(RegisteredSubjectProperty member, IUserPermissions permissions)
    {
        if (permissions.CanRead(member))
            return true;

        // Asked again after the version was read: a change between the refusal and that read would compute nothing again.
        _ = PathsVersion;
        return permissions.CanRead(member);
    }

    /// <summary>
    /// Converts canonical path to route path by replacing brackets with slashes.
    /// /Items[0]/Name → /Items/0/Name
    /// </summary>
    internal static string CanonicalToRoute(string canonicalPath)
    {
        if (!canonicalPath.Contains('['))
            return canonicalPath;

        var sb = new StringBuilder(canonicalPath.Length);
        foreach (var ch in canonicalPath)
        {
            if (ch == '[')
                sb.Append(Separator);
            else if (ch != ']')
                sb.Append(ch);
        }
        return sb.ToString();
    }

    // Each member the path reads through is added to members and refused unless the viewer may read it.
    private IInterceptorSubject? ResolveInternal(
        ISubjectRegistry? registry,
        IInterceptorSubject baseSubject,
        string path,
        PathStyle style,
        IUserPermissions permissions,
        List<RegisteredSubjectProperty>? members,
        ISubjectPathRecorder? recorder)
    {
        if (string.IsNullOrEmpty(path))
            return baseSubject;

        if (registry == null)
        {
            recorder?.MarkUnbounded();
            return null;
        }

        var segments = path.Split(Separator, StringSplitOptions.RemoveEmptyEntries);
        var current = baseSubject;

        for (var i = 0; i < segments.Length; i++)
        {
            var segment = Uri.UnescapeDataString(segments[i]);

            // Parse property name and optional bracket index (Canonical only)
            string propertyName;
            string? index = null;

            if (style == PathStyle.Canonical)
            {
                var bracketStart = segment.IndexOf('[');
                if (bracketStart >= 0 && segment.EndsWith(']'))
                {
                    propertyName = segment[..bracketStart];
                    index = segment[(bracketStart + 1)..^1];
                }
                else
                {
                    propertyName = segment;
                }
            }
            else
            {
                propertyName = segment;
            }

            var registered = registry.TryGetRegisteredSubject(current);
            if (registered == null)
            {
                recorder?.MarkUnbounded();
                return null;
            }

            var property = registered.TryGetProperty(propertyName);
            if (property == null)
            {
                // Added later as a dynamic property, it takes precedence over a child of [InlinePaths].
                recorder?.AddProperty(new PropertyReference(current, propertyName));
            }

            if (property is not { CanContainSubjects: true })
            {
                // No direct property match - try [InlinePaths] fallback
                var inlinePathsPropertyName = InlinePathsAttribute.GetInlinePathsPropertyName(current.GetType());
                if (inlinePathsPropertyName != null)
                {
                    var childrenProperty = registered.TryGetProperty(inlinePathsPropertyName);
                    recorder?.AddProperty(childrenProperty?.Reference ?? new PropertyReference(current, inlinePathsPropertyName));
                    if (childrenProperty is { Reference.Metadata.IsIntercepted: false })
                        recorder?.MarkUnbounded();
                    if (childrenProperty?.GetValue() is { } childrenValue)
                    {
                        var childSubject = SubjectPathResolverExtensions.FindChildByIndex(childrenProperty, childrenValue, segment);
                        if (childSubject is not null)
                        {
                            if (!ReadThrough(childrenProperty, permissions, members))
                                return null;

                            current = childSubject;
                            continue;
                        }
                    }
                }
                return null;
            }

            recorder?.AddProperty(property.Reference);

            // A property that is not intercepted is no parent of the subject it returns, so the route tells neither the
            // attachment of that subject nor, for a plain property, a change of its value.
            if (!property.Reference.Metadata.IsIntercepted)
                recorder?.MarkUnbounded();

            if (!ReadThrough(property, permissions, members))
                return null;

            var value = property.GetValue();
            if (value == null)
                return null;

            // Direct subject reference
            if (property.IsSubjectReference)
            {
                if (value is not IInterceptorSubject subject)
                    return null;
                current = subject;
                continue;
            }

            // Collection or dictionary - need index
            if (index == null && style == PathStyle.Route)
            {
                // Route: consume next segment as index
                if (i + 1 >= segments.Length)
                    return null;
                index = Uri.UnescapeDataString(segments[++i]);
            }

            if (index == null)
                return null;

            var found = SubjectPathResolverExtensions.FindChildByIndex(property, value, index);
            if (found == null)
                return null;

            current = found;
        }

        return current;
    }

    private bool ReadThrough(RegisteredSubjectProperty member, IUserPermissions permissions, List<RegisteredSubjectProperty>? members)
    {
        members?.Add(member);
        return CanRead(member, permissions);
    }

    // Asking the registry records the graph state of each subject for the running derived getter. Several parents, each
    // of which may lead to the root, and a chain too long to follow depend on the version. Without this, the value published
    // before an ancestor moved away would stay with a consumer that checks no permissions, such as a connector.
    private void RecordAncestors(IInterceptorSubject subject)
    {
        for (var depth = 0; depth < MaximumRecordedAncestors; depth++)
        {
            if (Registry?.TryGetRegisteredSubject(subject) is not { Parents: { IsEmpty: false } parents })
                return;

            if (parents.Length > 1)
                break;

            subject = parents[0].Property.Subject;
        }

        _derivedRouteRecorder.MarkUnbounded();
    }

    private static IReadOnlyList<string> ComputeCanonicalPaths(
        IInterceptorSubject subject, IInterceptorSubject? root, ISubjectRegistry? registry, ISubjectPathRecorder? recorder)
    {
        // Root subject's canonical path is "/"
        if (subject == root)
            return ["/"];

        if (registry == null)
        {
            recorder?.MarkUnbounded();
            return Array.Empty<string>();
        }

        var registered = registry.TryGetRegisteredSubject(subject);
        if (registered == null)
        {
            recorder?.MarkUnbounded();
            return Array.Empty<string>();
        }

        // Every parent gives a path, so a gained parent may give the shortest one.
        var parents = registered.Parents;
        recorder?.AddParentStep(subject, parents);
        if (parents.Length == 0)
        {
            // Without a root, the subject may become the root, which changes nothing in the graph.
            if (root is null)
                recorder?.MarkUnbounded();

            return Array.Empty<string>();
        }

        var paths = new List<string>();
        var visited = new HashSet<IInterceptorSubject>(ReferenceEqualityComparer.Instance);

        foreach (var parent in parents)
        {
            var pathSegments = new List<string>();
            if (BuildPathRecursive(subject, parent, pathSegments, visited, registry, root, recorder))
            {
                pathSegments.Reverse();
                paths.Add("/" + string.Join(Separator, pathSegments));
            }
        }

        if (paths.Count > 1)
        {
            // Order by path depth (number of '/' separators) so the shallowest path is first.
            // OrderBy is a documented stable sort: keys are computed once per element, and equal
            // keys preserve insertion order so paths at the same depth stay deterministic.
            paths = paths
                .OrderBy(static path =>
                {
                    var depth = 0;
                    foreach (var ch in path)
                    {
                        if (ch == Separator) depth++;
                    }
                    return depth;
                })
                .ToList();
        }

        return paths.Count > 0 ? paths : Array.Empty<string>();
    }

    private static bool BuildPathRecursive(
        IInterceptorSubject currentSubject,
        SubjectPropertyParent parent,
        List<string> pathSegments,
        HashSet<IInterceptorSubject> visited,
        ISubjectRegistry registry,
        IInterceptorSubject? root,
        ISubjectPathRecorder? recorder)
    {
        if (!visited.Add(currentSubject))
            return false;

        try
        {
            var parentSubject = parent.Property.Subject;
            recorder?.AddProperty(parent.Property.Reference);

            var isInlinePathsProperty = InlinePathsAttribute.IsInlinePathsProperty(
                parentSubject.GetType(), parent.Property.Name);

            string segment;
            if (parent.Index != null)
            {
                // InlinePaths: just the key (dots are fine with / separator)
                var index = PathExtensions.FormatPathIndex(parent.Index);
                segment = isInlinePathsProperty ? index :
                    // Regular collection/dict: PropertyName[index]
                    $"{parent.Property.Name}[{index}]";
            }
            else
            {
                segment = parent.Property.Name;
            }

            pathSegments.Add(segment);

            if (root != null && parentSubject == root)
                return true;

            var parentRegistered = registry.TryGetRegisteredSubject(parentSubject);
            if (parentRegistered == null)
            {
                recorder?.MarkUnbounded();
                return false;
            }

            // Read once: a detach between two reads gives a parent and then none.
            var grandparents = parentRegistered.Parents;

            // The first parent of an ancestor stays first when it gains another one, but an ancestor without parents
            // gains a first one through a property that is not on the route.
            if (grandparents.Length == 0)
            {
                recorder?.MarkUnbounded();
                return true;
            }

            return BuildPathRecursive(parentSubject, grandparents[0], pathSegments, visited, registry, root, recorder);
        }
        finally
        {
            visited.Remove(currentSubject);
        }
    }

    // The route of a cached result, replayed in the order it was recorded: the parent step of the subject of GetPaths,
    // the only one a cached resolution records, then the properties. Immutable, so that an entry computed again with the
    // same route keeps the instance.
    private sealed class RecordedRoute(
        PropertyReference[] properties, IInterceptorSubject? parentStepSubject, ImmutableArray<SubjectPropertyParent> parentStepParents, bool isUnbounded)
    {
        public PropertyReference[] Properties { get; } = properties;

        public IInterceptorSubject? ParentStepSubject { get; } = parentStepSubject;

        public ImmutableArray<SubjectPropertyParent> ParentStepParents { get; } = parentStepParents;

        public bool IsUnbounded { get; } = isUnbounded;

        public void Replay(ISubjectPathRecorder recorder)
        {
            if (ParentStepSubject is not null)
                recorder.AddParentStep(ParentStepSubject, ParentStepParents);

            foreach (var property in Properties)
                recorder.AddProperty(property);

            if (IsUnbounded)
                recorder.MarkUnbounded();
        }
    }

    // Records a route as reads of the running derived getter: the graph state of each subject on it, its properties, and
    // the version where it is unbounded.
    private sealed class DerivedRouteRecorder(SubjectPathsVersion pathsVersion) : ISubjectPathRecorder
    {
        public void AddProperty(PropertyReference property)
        {
            DerivedGraphDependencies.RecordRead(property.Subject);

            // A name that the path did not find is no property: its tracking data would stay with the subject for good.
            if (property.Subject.Properties.ContainsKey(property.Name))
                PropertyAccessObservation.ReadObserver?.OnPropertyRead(new PropertyReadObservation(property));
        }

        public void AddParentStep(IInterceptorSubject subject, ImmutableArray<SubjectPropertyParent> parents) =>
            DerivedGraphDependencies.RecordRead(subject);

        public void MarkUnbounded() => _ = pathsVersion.Value;
    }

    // Records the route of a cache miss, reused by the thread that takes it until it returns it, so that a route equal to
    // the one of the entry before allocates nothing.
    private sealed class RouteBuffer : ISubjectPathRecorder
    {
        [ThreadStatic]
        private static RouteBuffer? _free;

        private readonly List<PropertyReference> _properties = [];
        private IInterceptorSubject? _parentStepSubject;
        private ImmutableArray<SubjectPropertyParent> _parentStepParents;
        private bool _isUnbounded;

        public static RouteBuffer Take()
        {
            var buffer = _free ?? new RouteBuffer();
            _free = null;
            return buffer;
        }

        public static void Return(RouteBuffer buffer)
        {
            buffer._properties.Clear();
            buffer._parentStepSubject = null;
            buffer._parentStepParents = default;
            buffer._isUnbounded = false;
            _free = buffer;
        }

        public void AddProperty(PropertyReference property) => _properties.Add(property);

        public void AddParentStep(IInterceptorSubject subject, ImmutableArray<SubjectPropertyParent> parents)
        {
            // Only GetPaths records into a cached route, and it records one step; a second one would be lost here.
            Debug.Assert(_parentStepSubject is null, "A cached route keeps one parent step.");
            _parentStepSubject = subject;
            _parentStepParents = parents;
        }

        public void MarkUnbounded() => _isUnbounded = true;

        public RecordedRoute ToRoute(RecordedRoute? previous)
        {
            if (previous is not null &&
                previous.IsUnbounded == _isUnbounded &&
                ReferenceEquals(previous.ParentStepSubject, _parentStepSubject) &&
                previous.ParentStepParents.AsSpan().SequenceEqual(_parentStepParents.AsSpan()) &&
                previous.Properties.AsSpan().SequenceEqual(CollectionsMarshal.AsSpan(_properties)))
            {
                return previous;
            }

            return new RecordedRoute([.. _properties], _parentStepSubject, _parentStepParents, _isUnbounded);
        }
    }
}
