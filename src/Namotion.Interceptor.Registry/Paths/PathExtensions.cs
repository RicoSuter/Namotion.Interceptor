using System.Buffers;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Change;

namespace Namotion.Interceptor.Registry.Paths;

/// <summary>
/// Extension methods for path operations on subjects and properties.
/// </summary>
public static class PathExtensions
{
    /// <summary>
    /// Depth at which the single-parent walk starts tracking visited subjects, keeping the shallow common
    /// case allocation-free; past it a revisit means a cycle and the walk returns null. An allocation
    /// threshold only, not a depth limit: acyclic chains of any length still resolve.
    /// </summary>
    private const int CycleDetectionDepthThreshold = 256;

    /// <summary>
    /// Parses a path string into segments with their index text. Empty segments are skipped. The resolvers type
    /// index text by the container a segment addresses, see <see cref="TryGetPropertyFromPath(PathProviderBase, RegisteredSubject, string)"/>.
    /// </summary>
    /// <exception cref="FormatException">The path is malformed.</exception>
    public static List<(string segment, string? index)> ParsePath(this PathProviderBase pathProvider, string path)
        => pathProvider.TryParsePath(path, out var segments, out var error) ? segments : throw new FormatException(error);

    /// <summary>
    /// Parses a path string into segments with their unquoted index text. Empty segments are skipped.
    /// </summary>
    /// <param name="pathProvider">The path provider defining the separator and index characters.</param>
    /// <param name="path">The path to parse.</param>
    /// <param name="segments">The segment names with their index text, or null when the path is malformed.</param>
    /// <param name="error">The reason and position when the path is malformed, otherwise null.</param>
    /// <returns>True when the path is well formed.</returns>
    public static bool TryParsePath(
        this PathProviderBase pathProvider,
        string path,
        [NotNullWhen(true)] out List<(string segment, string? index)>? segments,
        [NotNullWhen(false)] out string? error)
    {
        var reader = new PathSegmentReader(pathProvider, path);
        var result = new List<(string segment, string? index)>();
        while (reader.TryRead(out var segment))
        {
            result.Add((segment.GetName(), segment.GetIndex()));
        }

        if (reader.IsMalformed)
        {
            segments = null;
            error = reader.Error!;
            return false;
        }

        segments = result;
        error = null;
        return true;
    }

    /// <summary>
    /// Tries to get a property from a path starting at the given subject. Every segment's property must be one paths may
    /// pass, see <see cref="PathProviderExtensions.IsPropertyEffectivelyIncluded"/>, otherwise the path is not found.
    /// </summary>
    /// <param name="pathProvider">The path provider to use.</param>
    /// <param name="rootSubject">The root subject to start from.</param>
    /// <param name="path">The path to resolve.</param>
    /// <returns>
    /// The property and the key of its last segment, or null when the path is malformed or not found. The key is the
    /// collection position, or the dictionary key typed to the dictionary's key type (for key types other than
    /// string, integer, <see cref="Guid"/> and enum, the matching entry's key, or the text when no entry matches),
    /// also when no entry exists at it. Null when the last segment carries no key.
    /// </returns>
    public static (RegisteredSubjectProperty Property, object? Index)? TryGetPropertyFromPath(
        this PathProviderBase pathProvider,
        RegisteredSubject rootSubject,
        string path)
        => pathProvider.TryGetPropertyFromPath(rootSubject, path, createMissingSubject: null);

    /// <summary>
    /// Tries to get a property from a path starting at the given subject, creating missing referenced subjects on the
    /// way. Every segment's property must be one paths may pass, see <see cref="PathProviderExtensions.IsPropertyEffectivelyIncluded"/>,
    /// otherwise the path is not found.
    /// </summary>
    /// <param name="pathProvider">The path provider to use.</param>
    /// <param name="rootSubject">The root subject to start from.</param>
    /// <param name="path">The path to resolve.</param>
    /// <param name="createMissingSubject">
    /// Called for a subject reference on the way whose value is null. It creates and assigns the subject and returns
    /// it, or returns null to report the path as not found. Not called for missing collection or dictionary items, and
    /// not called at all for a malformed path. When null, a null reference on the way reports the path as not found.
    /// </param>
    /// <returns>The property and the key of its last segment as in <see cref="TryGetPropertyFromPath(PathProviderBase, RegisteredSubject, string)"/>, or null.</returns>
    public static (RegisteredSubjectProperty Property, object? Index)? TryGetPropertyFromPath(
        this PathProviderBase pathProvider,
        RegisteredSubject rootSubject,
        string path,
        Func<RegisteredSubjectProperty, IInterceptorSubject?>? createMissingSubject)
        => TryResolvePath(pathProvider, rootSubject, path, createMissingSubject, resolveLastChild: false,
            out var property, out var index, out _)
            ? (property, index)
            : null;

    /// <summary>
    /// Tries to get a subject from a path starting at the given subject. Every segment's property must be one paths may
    /// pass, see <see cref="PathProviderExtensions.IsPropertyEffectivelyIncluded"/>, otherwise the path is not found.
    /// Handles indices on the last segment (e.g., "Children[key]" resolves to the child subject).
    /// For paths ending in a subject reference property without an index (e.g., "Device"),
    /// the referenced subject is returned.
    /// </summary>
    /// <param name="pathProvider">The path provider to use.</param>
    /// <param name="rootSubject">The root subject to start from.</param>
    /// <param name="path">The path to resolve.</param>
    /// <returns>The subject at the path, or null if not found.</returns>
    public static RegisteredSubject? TryGetSubjectFromPath(
        this PathProviderBase pathProvider,
        RegisteredSubject rootSubject,
        string path)
    {
        if (!TryResolvePath(pathProvider, rootSubject, path, createMissingSubject: null, resolveLastChild: true,
                out var property, out var index, out var child))
        {
            return null;
        }

        var subject = index is not null ? child : property.GetValue() as IInterceptorSubject;
        return subject?.TryGetRegisteredSubject();
    }

    private static bool TryResolvePath(
        PathProviderBase pathProvider,
        RegisteredSubject rootSubject,
        string path,
        Func<RegisteredSubjectProperty, IInterceptorSubject?>? createMissingSubject,
        bool resolveLastChild,
        [NotNullWhen(true)] out RegisteredSubjectProperty? property,
        out object? index,
        out IInterceptorSubject? child)
    {
        property = null;
        index = null;
        child = null;

        var reader = new PathSegmentReader(pathProvider, path);
        if (!reader.HasNext)
        {
            return false;
        }

        // Without a hook the walk has no side effects, so a malformed tail is found on the way. With one, a subject
        // could be created before the tail is read, so the whole path is checked first.
        if (createMissingSubject is not null && !IsWellFormed(reader))
        {
            return false;
        }

        var currentSubject = rootSubject;
        while (true)
        {
            if (!reader.TryRead(out var segment))
            {
                return Fail(out property, out index, out child);
            }

            var isLastSegment = !reader.HasNext;
            if (!TryResolveSegment(pathProvider, currentSubject, segment, !isLastSegment || resolveLastChild, out property, out index, out child))
            {
                return Fail(out property, out index, out child);
            }

            if (isLastSegment)
            {
                return true;
            }

            IInterceptorSubject? next;
            if (index is not null)
            {
                next = child;
            }
            else
            {
                next = property.GetValue() as IInterceptorSubject;
                if (next is null && createMissingSubject is not null && property.IsSubjectReference)
                {
                    next = createMissingSubject(property);
                }
            }

            var registered = next?.TryGetRegisteredSubject();
            if (registered is null)
            {
                return Fail(out property, out index, out child);
            }

            currentSubject = registered;
        }
    }

    private static bool Fail(out RegisteredSubjectProperty? property, out object? index, out IInterceptorSubject? child)
    {
        property = null;
        index = null;
        child = null;
        return false;
    }

    /// <summary>
    /// Reads the rest of the path on a copy of <paramref name="reader"/>, so the caller's reader does not advance.
    /// </summary>
    private static bool IsWellFormed(PathSegmentReader reader)
    {
        while (reader.TryRead(out _))
        {
        }

        return !reader.IsMalformed;
    }

    /// <summary>
    /// Resolves one segment on a subject: the property it names, which paths may pass (see
    /// <see cref="PathProviderExtensions.IsPropertyEffectivelyIncluded"/>), and, when the segment carries a key (an index, or an
    /// [InlinePaths] key that is the segment itself), the typed key and, when requested, the subject stored at it.
    /// </summary>
    private static bool TryResolveSegment(
        PathProviderBase pathProvider,
        RegisteredSubject subject,
        in PathSegment segment,
        bool resolveChild,
        [NotNullWhen(true)] out RegisteredSubjectProperty? property,
        out object? key,
        out IInterceptorSubject? child)
    {
        key = null;
        child = null;

        var name = segment.GetName();
        if (!pathProvider.TryGetPropertyFromSegment(subject, name, out property) ||
            !pathProvider.TryGetEffectivelyIncludedSegment(property, out var ownSegment))
        {
            property = null;
            return false;
        }

        var isInlinePathsKey = IsInlinePathsKey(property, name, ownSegment);
        bool resolved;
        if (segment.HasIndex)
        {
            // Path building never emits a bare inline key followed by an index, so a wrong name is not accepted.
            resolved = !isInlinePathsKey &&
                PathIndexResolver.TryResolve(property, segment.Index, null, resolveChild, out key, out child);
        }
        else if (isInlinePathsKey)
        {
            resolved = PathIndexResolver.TryResolve(property, name, name, resolveChild, out key, out child);
        }
        else
        {
            return true;
        }

        if (!resolved)
        {
            property = null;
        }

        return resolved;
    }

    /// <summary>
    /// A bare segment is an [InlinePaths] key when it resolved to the inline property without naming it.
    /// </summary>
    private static bool IsInlinePathsKey(RegisteredSubjectProperty property, string segment, string ownSegment)
        => segment != ownSegment && property.IsInlinePathsProperty;

    /// <summary>
    /// Gets whether the key text of an [InlinePaths] property has a bare spelling: a non-empty name that contains neither
    /// the path separator nor the index-open character and differs from the property's own segment. A path that
    /// <see cref="TryGetPath(RegisteredSubjectProperty, PathProviderBase, IInterceptorSubject?, object?)"/> builds uses the
    /// bare spelling only while the text also resolves to the property.
    /// </summary>
    /// <param name="pathProvider">The path provider.</param>
    /// <param name="keyText">The key as formatted for a path, see <see cref="FormatPathIndex"/>.</param>
    /// <param name="ownSegment">The segment of the [InlinePaths] property.</param>
    /// <returns>True when the key has a bare spelling; otherwise, false.</returns>
    public static bool IsBareInlineKeySpelling(this PathProviderBase pathProvider, string keyText, string ownSegment)
    {
        ArgumentNullException.ThrowIfNull(pathProvider);
        ArgumentNullException.ThrowIfNull(keyText);
        ArgumentNullException.ThrowIfNull(ownSegment);

        return IsBareInlineKeySpelling(pathProvider.GetCharacters(), keyText, ownSegment);
    }

    private static bool IsBareInlineKeySpelling(PathCharacters characters, string keyText, string ownSegment)
        => keyText.Length > 0 &&
           keyText.AsSpan().IndexOfAny(characters.Separator, characters.IndexOpen) < 0 &&
           keyText != ownSegment;

    /// <summary>
    /// Gets all properties from a collection of paths, resolved as <see cref="TryGetPropertyFromPath(PathProviderBase, RegisteredSubject, string)"/> does.
    /// </summary>
    /// <param name="pathProvider">The path provider to use.</param>
    /// <param name="rootSubject">The root subject to start from.</param>
    /// <param name="paths">The paths to resolve.</param>
    /// <returns>An enumerable of property and index tuples that were found; paths not found are skipped.</returns>
    public static IEnumerable<(RegisteredSubjectProperty Property, object? Index)> GetPropertiesFromPaths(
        this PathProviderBase pathProvider,
        RegisteredSubject rootSubject,
        IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            var result = pathProvider.TryGetPropertyFromPath(rootSubject, path);
            if (result is not null)
            {
                yield return result.Value;
            }
        }
    }

    /// <summary>
    /// Formats a collection position or dictionary key as path key text: a string as is, an
    /// <see cref="IFormattable"/> with the invariant culture, anything else with <see cref="object.ToString"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is null.</exception>
    public static string FormatPathIndex(object key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return PathSyntax.FormatIndex(key);
    }

    /// <summary>
    /// Gets the structural property path using the default path provider (BrowseName segments joined with
    /// '.'). A convenience over the path-provider overload using <see cref="DefaultPathProvider.Instance"/>.
    /// </summary>
    /// <param name="property">The property to compute the path for.</param>
    /// <param name="rootSubject">
    /// Optional root to make the path relative to. When <c>null</c>, the canonical absolute path is returned;
    /// when provided, <c>null</c> is returned if the property is not reachable from that root.
    /// </param>
    /// <returns>The path, or <c>null</c> when a given root is not reachable, the parent chain has a cycle, or an attribute takes the segment of an [InlinePaths] property the path would name, see <see cref="TryGetPath(RegisteredSubjectProperty, PathProviderBase, IInterceptorSubject?, object?)"/>.</returns>
    public static string? TryGetPath(this RegisteredSubjectProperty property, IInterceptorSubject? rootSubject = null)
        => property.TryGetPath(DefaultPathProvider.Instance, rootSubject);

    /// <summary>
    /// Gets the complete path of the given property.
    /// </summary>
    /// <param name="property">The property.</param>
    /// <param name="pathProvider">The path provider.</param>
    /// <param name="rootSubject">The root subject or null.</param>
    /// <param name="propertyIndex">Optional index for the property (e.g., dictionary key or collection index).
    /// When provided, the property path includes this index, which is useful for computing
    /// the path to a child subject held at a specific index within this property.</param>
    /// <returns>The path, or null when paths may not pass the property or a property holding it up to the root (see <see cref="PathProviderExtensions.IsPropertyEffectivelyIncluded"/>), a given root is not reachable, the parent chain has a cycle, or another included property of its subject has the segment of an [InlinePaths] property the path would name, as the property itself or with a key that needs the explicit form.</returns>
    /// <remarks>
    /// A built path passes only properties the provider includes, and <see cref="TryGetPropertyFromPath(PathProviderBase, RegisteredSubject, string)"/> with the
    /// same provider resolves it back to the same property when the provider resolves the segments it gives. This does
    /// not hold for attributes whose segment is the bare attribute name, as with <see cref="DefaultPathProvider"/>: two
    /// attributes with the same name on one subject, or an attribute named like a property, share a segment and resolve
    /// to the first of them in property order. The [InlinePaths] property instead yields its segment to such an
    /// attribute wherever it is declared and then has no path itself. When a
    /// subject on the way has several parents and <paramref name="rootSubject"/> is given, the path is the first path,
    /// in parent order, that reaches the root through properties the provider includes; without a root it follows
    /// the first parent of each subject. Keys are formatted with their invariant text, quoted when the text is empty,
    /// starts with <c>'</c> or contains <see cref="PathProviderBase.IndexClose"/>. A built path resolves back to the
    /// same entry for collection positions and string, integer, <see cref="Guid"/> and enum keys. For other key types
    /// it does when the key's text is unique within its dictionary, otherwise the first entry with that text wins. A
    /// segment that contains the separator is kept as is and does not resolve back.
    /// </remarks>
    public static string? TryGetPath(this RegisteredSubjectProperty property, PathProviderBase pathProvider, IInterceptorSubject? rootSubject, object? propertyIndex = null)
    {
        if (!pathProvider.TryGetEffectivelyIncludedSegment(property, out var leafSegment))
        {
            return null;
        }

        var characters = pathProvider.GetCharacters();

        var frames = PooledFrames.Rent();
        try
        {
            if (!TryBuildPathFrames(property, leafSegment, pathProvider, rootSubject, propertyIndex, ref frames))
            {
                return null;
            }

            var builder = new StringBuilder();
            for (var i = frames.Count - 1; i >= 0; i--)
            {
                var (frameProperty, index, segment) = frames[i];

                if (frameProperty.IsInlinePathsProperty)
                {
                    // [InlinePaths] frames emit just the key where it resolves back as that key.
                    if (index is not null)
                    {
                        if (!TryAppendInlineKey(builder, pathProvider, characters, frameProperty, index, segment))
                        {
                            return null;
                        }

                        continue;
                    }

                    if (!IsOwnSegmentOfInlineProperty(pathProvider, frameProperty, segment))
                    {
                        return null;
                    }
                }

                if (builder.Length > 0)
                {
                    builder.Append(characters.Separator);
                }

                builder.Append(segment);
                if (index is not null)
                {
                    PathSyntax.AppendIndex(builder, index, characters);
                }
            }

            return builder.Length > 0 ? builder.ToString() : null;
        }
        finally
        {
            frames.Return();
        }
    }

    /// <summary>
    /// Gets whether <see cref="TryGetPath(RegisteredSubjectProperty, PathProviderBase, IInterceptorSubject?, object?)"/>
    /// finds a path from <paramref name="property"/> to <paramref name="rootSubject"/> through properties
    /// <paramref name="pathProvider"/> effectively includes, without building the path string.
    /// </summary>
    /// <param name="property">The property.</param>
    /// <param name="pathProvider">The path provider.</param>
    /// <param name="rootSubject">The root subject.</param>
    /// <returns>True when such a path exists; otherwise, false.</returns>
    /// <remarks>
    /// When this returns true, <c>TryGetPath</c> can still return null for a path through an [InlinePaths] property
    /// whose segment another property has.
    /// </remarks>
    public static bool HasPath(this RegisteredSubjectProperty property, PathProviderBase pathProvider, IInterceptorSubject rootSubject)
    {
        if (!pathProvider.TryGetEffectivelyIncludedSegment(property, out var leafSegment))
        {
            return false;
        }

        var frames = PooledFrames.Rent();
        try
        {
            return TryBuildPathFrames(property, leafSegment, pathProvider, rootSubject, propertyIndex: null, ref frames);
        }
        finally
        {
            frames.Return();
        }
    }

    private static bool TryAppendInlineKey(
        StringBuilder builder, PathProviderBase pathProvider, PathCharacters characters,
        RegisteredSubjectProperty property, object index, string ownSegment)
    {
        var text = PathSyntax.FormatIndex(index);
        if (builder.Length > 0)
        {
            builder.Append(characters.Separator);
        }

        if (CanBuildBareInlineKey(pathProvider, characters, property, text, ownSegment))
        {
            builder.Append(text);
            return true;
        }

        if (!IsOwnSegmentOfInlineProperty(pathProvider, property, ownSegment))
        {
            return false;
        }

        builder.Append(ownSegment);
        PathSyntax.AppendIndexText(builder, text, characters);
        return true;
    }

    /// <summary>
    /// Whether <paramref name="ownSegment"/> still resolves to the [InlinePaths] <paramref name="property"/>, which yields
    /// it to any other included property of its subject with that segment.
    /// </summary>
    private static bool IsOwnSegmentOfInlineProperty(
        PathProviderBase pathProvider, RegisteredSubjectProperty property, string ownSegment)
        => pathProvider.TryGetPropertyFromSegment(property.Parent, ownSegment, out var ownProperty) &&
           ownProperty.Name == property.Name;

    /// <summary>
    /// Mirrors <see cref="IsInlinePathsKey"/>: resolving takes the bare text as this key only when the text has the
    /// spelling of <see cref="IsBareInlineKeySpelling(PathProviderBase, string, string)"/> and resolves to the inline property.
    /// </summary>
    private static bool CanBuildBareInlineKey(
        PathProviderBase pathProvider, PathCharacters characters, RegisteredSubjectProperty property, string text, string ownSegment)
        => IsBareInlineKeySpelling(characters, text, ownSegment) &&
           pathProvider.TryGetPropertyFromSegment(property.Parent, text, out var keyProperty) &&
           keyProperty.Name == property.Name;

    /// <summary>
    /// Fills <paramref name="frames"/> (leaf-first) with the chain from <paramref name="property"/> up to
    /// <paramref name="rootSubject"/> (the topmost frame is owned by the root), or to the absolute top when
    /// <paramref name="rootSubject"/> is null, through properties <paramref name="pathProvider"/> effectively includes (see
    /// <see cref="PathProviderExtensions.IsPropertyEffectivelyIncluded"/>), each with its segment; the leaf itself is not checked.
    /// Returns false when a root is requested but not reachable, or the chain passes an excluded property.
    /// <para>
    /// When a root is requested, the parent graph is searched across all parents so a shared subject (DAG)
    /// resolves through whichever parent reaches the root. A cycle is reported as false (no finite path)
    /// rather than throwing.
    /// </para>
    /// </summary>
    private static bool TryBuildPathFrames(
        RegisteredSubjectProperty property, string leafSegment, PathProviderBase pathProvider, IInterceptorSubject? rootSubject,
        object? propertyIndex, ref PooledFrames frames)
    {
        frames.Add((property, propertyIndex, leafSegment));

        // Cheap first-parent walk for the common single-parent chain (no visited-set allocation); falls
        // back to a full multi-parent search at the first branch when a root is requested.
        var current = property;
        HashSet<RegisteredSubject>? visited = null;
        var depth = 0;

        while (true)
        {
            if (rootSubject is not null && current.Subject == rootSubject)
            {
                return true;
            }

            // Snapshot once: Parents locks and returns a fresh copy per call, so reading it twice
            // (length + indexer) would race a concurrent detach.
            var parents = current.Parent.Parents;
            if (parents.Length == 0)
            {
                // Absolute top: the full path when no root was requested, else the root is unreachable.
                return rootSubject is null;
            }

            if (rootSubject is not null && parents.Length > 1)
            {
                // First parent may not reach the root, so search all parents from the leaf.
                frames.Reset();
                return TrySearchToRoot(property, leafSegment, pathProvider, propertyIndex, rootSubject, ref frames);
            }

            // Start tracking only past the threshold; a revisit then means a cycle (no finite path) -> false.
            if (++depth > CycleDetectionDepthThreshold && !(visited ??= []).Add(current.Parent))
            {
                return false;
            }

            var parent = parents[0];
            if (!pathProvider.TryGetEffectivelyIncludedSegment(parent.Property, out var parentSegment))
            {
                return false;
            }

            frames.Add((parent.Property, parent.Index, parentSegment));
            current = parent.Property;
        }
    }

    /// <summary>
    /// Iterative (explicit-stack) depth-first search that fills <paramref name="frames"/> (leaf-first) with
    /// a chain from <paramref name="property"/> up to <paramref name="rootSubject"/> through properties
    /// <paramref name="pathProvider"/> effectively includes (see <see cref="PathProviderExtensions.IsPropertyEffectivelyIncluded"/>), each with its
    /// segment, returning false when the root is not reachable that way. Cycles are pruned per branch; unreachable
    /// owners are memoized so a shared subject in a DAG is explored once, keeping the search linear and overflow-free
    /// for arbitrarily deep graphs.
    /// </summary>
    private static bool TrySearchToRoot(
        RegisteredSubjectProperty property, string leafSegment, PathProviderBase pathProvider, object? propertyIndex,
        IInterceptorSubject rootSubject, ref PooledFrames frames)
    {
        frames.Add((property, propertyIndex, leafSegment));
        if (property.Subject == rootSubject)
        {
            return true;
        }

        // visiting = owners on the current branch (cycle pruning); unreachable = owners that cannot reach
        // the root. Memoizing unconditionally is sound: a subject reachable only via a parent already on
        // the path is found through that parent's other branches first, returning before its memo is read.
        var visiting = new HashSet<RegisteredSubject>();
        var unreachable = new HashSet<RegisteredSubject>();

        // stack mirrors frames (minus the leaf): each entry expands the owner one frame leads into.
        var stack = new List<SearchFrame>(8);
        visiting.Add(property.Parent);
        stack.Add(new SearchFrame { Owner = property.Parent, Parents = property.Parent.Parents });

        while (stack.Count > 0)
        {
            var topIndex = stack.Count - 1;
            var top = stack[topIndex];

            if (top.NextParentIndex < top.Parents.Length)
            {
                var parent = top.Parents[top.NextParentIndex];
                top.NextParentIndex++;
                stack[topIndex] = top; // top is a copy; write the advanced cursor back

                var parentProperty = parent.Property;
                if (!pathProvider.TryGetEffectivelyIncludedSegment(parentProperty, out var parentSegment))
                {
                    continue;
                }

                frames.Add((parentProperty, parent.Index, parentSegment));

                if (parentProperty.Subject == rootSubject)
                {
                    return true;
                }

                var owner = parentProperty.Parent;
                if (unreachable.Contains(owner) || !visiting.Add(owner))
                {
                    frames.RemoveLast(); // unreachable or a cycle here: skip this edge
                    continue;
                }

                stack.Add(new SearchFrame { Owner = owner, Parents = owner.Parents });
            }
            else
            {
                // No parent reached the root, so this owner cannot either: memoize and backtrack.
                visiting.Remove(top.Owner);
                unreachable.Add(top.Owner);
                stack.RemoveAt(topIndex);
                if (stack.Count > 0)
                {
                    frames.RemoveLast(); // the leaf frame has no edge above it
                }
            }
        }

        return false;
    }

    /// <summary>
    /// A node of the iterative search: an owner, a snapshot of its parents taken once (so a concurrent
    /// detach cannot race the walk), and a cursor over them.
    /// </summary>
    private struct SearchFrame
    {
        public RegisteredSubject Owner;
        public ImmutableArray<SubjectPropertyParent> Parents;
        public int NextParentIndex;
    }

    /// <summary>
    /// Growable leaf-first frame list backed by a pooled array (no per-call heap allocation). Returned arrays
    /// are cleared because a frame pins its whole subject subtree, which would otherwise survive a detach.
    /// </summary>
    private struct PooledFrames
    {
        private static readonly ArrayPool<(RegisteredSubjectProperty Property, object? Index, string Segment)> Pool = ArrayPool<(RegisteredSubjectProperty Property, object? Index, string Segment)>.Shared;

        private (RegisteredSubjectProperty Property, object? Index, string Segment)[] _array;

        public int Count { get; private set; }

        public static PooledFrames Rent() => new() { _array = Pool.Rent(16) };

        public readonly (RegisteredSubjectProperty Property, object? Index, string Segment) this[int index] => _array[index];

        public void Add(in (RegisteredSubjectProperty Property, object? Index, string Segment) frame)
        {
            if (Count == _array.Length)
            {
                var larger = Pool.Rent(_array.Length * 2);
                Array.Copy(_array, larger, Count);
                Pool.Return(_array, clearArray: true);
                _array = larger;
            }

            _array[Count++] = frame;
        }

        public void RemoveLast() => _array[--Count] = default;

        public void Reset()
        {
            Array.Clear(_array, 0, Count);
            Count = 0;
        }

        // Entries past Count are already cleared, so clearing the used ones is enough.
        public readonly void Return()
        {
            Array.Clear(_array, 0, Count);
            Pool.Return(_array);
        }
    }

    /// <summary>
    /// Gets all complete paths of the given properties.
    /// </summary>
    public static IEnumerable<(string path, RegisteredSubjectProperty property)> GetPaths(
        this IEnumerable<RegisteredSubjectProperty> properties, PathProviderBase pathProvider, IInterceptorSubject? rootSubject)
    {
        foreach (var property in properties)
        {
            var path = property.TryGetPath(pathProvider, rootSubject);
            if (path is not null)
            {
                yield return (path, property);
            }
        }
    }

    /// <summary>
    /// Gets all complete paths of the given property changes.
    /// </summary>
    public static IEnumerable<(string path, SubjectPropertyChange change)> GetPaths(
        this IEnumerable<SubjectPropertyChange> changes, PathProviderBase pathProvider, IInterceptorSubject? rootSubject)
    {
        foreach (var change in changes)
        {
            var registeredProperty = change.Property.TryGetRegisteredProperty();
            if (registeredProperty is not null)
            {
                var path = registeredProperty.TryGetPath(pathProvider, rootSubject);
                if (path is not null)
                {
                    yield return (path, change);
                }
            }
        }
    }
}
