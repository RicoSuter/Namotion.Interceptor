using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Connectors;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking.Lifecycle;
using Opc.Ua;
using Opc.Ua.Client;
using ReferenceEqualityComparer = System.Collections.Generic.ReferenceEqualityComparer;

namespace Namotion.Interceptor.OpcUa.Client.Loading;

/// <summary>
/// Per-load staged context. All ownership claims and property bindings are queued during
/// discovery and applied by <see cref="Commit"/>. A failure before <see cref="Commit"/> leaves the
/// model at its pre-load state, except for the dynamic properties and attributes that discovery
/// adds eagerly. A failure inside <see cref="Commit"/> releases the claims it established and
/// restores the bindings it applied. <see cref="Dispose"/> detaches every staged subject that
/// nothing references, after a failure as well as after a commit, so the registry sheds it, and
/// removes its items from <see cref="MonitoredItems"/>.
/// Unrelated to <c>Namotion.Interceptor.Tracking.Transactions.SubjectTransaction</c>,
/// which captures property-change scopes for the tracking layer.
/// </summary>
internal sealed class OpcUaLoadContext : IDisposable
{
    private readonly OpcUaSubjectClientSource _source;
    private readonly OpcUaClientConfiguration _configuration;
    private readonly LifecycleInterceptor _lifecycle;
    private readonly ILogger _logger;
    private readonly Dictionary<NodeId, IReadOnlyList<ReferenceDescription>> _browseCache = new();
    private readonly List<(PropertyReference Property, NodeId NodeId)> _pendingClaims = new();
    private readonly Dictionary<PropertyReference, int> _pendingClaimIndices = new(PropertyReference.Comparer);
    private readonly List<(RegisteredSubjectProperty Property, object? ExpectedValue, object? Value)> _pendingBindings = new();
    private readonly List<(IInterceptorSubject Subject, IInterceptorSubjectContext ParentContext)> _stagedSubjects = new();
    private readonly Dictionary<NodeId, IInterceptorSubject> _subjectsByNodeId = new();
    private readonly List<(IInterceptorSubject Subject, PropertyReference Property)> _sharedSubjects = new();

    public OpcUaLoadContext(
        ISession session,
        OpcUaSubjectClientSource source,
        OpcUaClientConfiguration configuration,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        Session = session;
        _source = source;
        _configuration = configuration;
        _lifecycle = source.RootSubject.Context.TryGetLifecycleInterceptor()!; // Required by the ownership manager.
        _logger = logger;
        CancellationToken = cancellationToken;
    }

    public ISession Session { get; }
    public List<MonitoredItem> MonitoredItems { get; } = new();

    /// <summary>
    /// Gets the variables of all levels, whose attributes are loaded once after the last level.
    /// </summary>
    public List<(RegisteredSubjectProperty Property, NodeId NodeId)> Variables { get; } = new();

    // Subjects are graph nodes by reference; a model with value equality would otherwise lose a sibling.
    public HashSet<IInterceptorSubject> LoadedSubjects { get; } = new(ReferenceEqualityComparer.Instance);
    public CancellationToken CancellationToken { get; }

    public NodeId? ResolveNodeId(ExpandedNodeId expandedNodeId)
    {
        return ExpandedNodeId.ToNodeId(expandedNodeId, Session.NamespaceUris);
    }

    public List<(ReferenceDescription Reference, NodeId NodeId)> DistinctByResolvedNodeId(
        IReadOnlyCollection<ReferenceDescription> references)
    {
        return Session.DistinctByResolvedNodeId(references, _logger);
    }

    public async Task<Dictionary<NodeId, IReadOnlyList<ReferenceDescription>>> BrowseAsync(
        IReadOnlyCollection<NodeId> nodeIds)
    {
        var view = new Dictionary<NodeId, IReadOnlyList<ReferenceDescription>>(nodeIds.Count);
        List<NodeId>? missing = null;
        foreach (var nodeId in nodeIds)
        {
            if (view.ContainsKey(nodeId))
            {
                continue;
            }

            if (_browseCache.TryGetValue(nodeId, out var cached))
            {
                view[nodeId] = cached;
            }
            else
            {
                (missing ??= new List<NodeId>(nodeIds.Count)).Add(nodeId);
            }
        }

        if (missing is { Count: > 0 })
        {
            var results = await Session.BrowseNodesAsync(
                missing,
                _configuration.MaxReferencesPerNode,
                _configuration.MaxBrowseContinuationRounds,
                _logger,
                CancellationToken).ConfigureAwait(false);

            foreach (var (nodeId, refs) in results)
            {
                _browseCache[nodeId] = refs;
                view[nodeId] = refs;
            }
        }

        return view;
    }

    /// <summary>
    /// Records the subject of a node, unless the load already found one for it.
    /// </summary>
    public void AddSubject(NodeId nodeId, IInterceptorSubject subject)
    {
        _subjectsByNodeId.TryAdd(nodeId, subject);
    }

    /// <summary>
    /// Returns the subject that this load already found for the node, which <paramref name="property"/> then shares,
    /// or null if there is none.
    /// </summary>
    public IInterceptorSubject? TryGetSharedSubject(NodeId nodeId, PropertyReference property)
    {
        if (!_subjectsByNodeId.TryGetValue(nodeId, out var subject))
        {
            return null;
        }

        _sharedSubjects.Add((subject, property));
        return subject;
    }

    /// <summary>
    /// Adds a property to the current registration of the subject, or returns null if the subject is detached.
    /// </summary>
    public RegisteredSubjectProperty? TryAddProperty(
        IInterceptorSubject subject, Func<RegisteredSubject, RegisteredSubjectProperty?> addProperty)
    {
        // Added to a registration that a detach and attach replaced meanwhile, the property would stay unregistered on
        // the subject, and every later load would fail to add it again.
        RegisteredSubjectProperty? property = null;
        TryRunWhileRegistered(subject, registeredSubject => property = addProperty(registeredSubject));
        return property;
    }

    /// <summary>
    /// Runs the action while no detach can change the registration of the subject, and reports whether it ran.
    /// </summary>
    private bool TryRunWhileRegistered(IInterceptorSubject subject, Action<RegisteredSubject> action)
    {
        var isRegistered = false;
        _lifecycle.TryRunWhileAttached(subject, () =>
        {
            // A staged subject stays attached when its discovering parent is detached, but reaches the registry no more.
            if (subject.TryGetRegisteredSubject() is { } registeredSubject)
            {
                isRegistered = true;
                action(registeredSubject);
            }
        });

        return isRegistered;
    }

    /// <summary>
    /// Queues the claim of a property that <see cref="Commit"/> makes and monitors. For a property that is reached
    /// through several nodes, the one with its node identifier or else the smallest NodeId wins, so that the outcome
    /// does not depend on the browse order.
    /// </summary>
    public void QueueClaim(PropertyReference property, NodeId nodeId)
    {
        if (!_pendingClaimIndices.TryGetValue(property, out var index))
        {
            _pendingClaimIndices[property] = _pendingClaims.Count;
            _pendingClaims.Add((property, nodeId));
            return;
        }

        var existingNodeId = _pendingClaims[index].NodeId;
        if (existingNodeId != nodeId)
        {
            _logger.LogWarning(
                "Duplicate claim for {Subject}.{Property} with different NodeId (existing: {ExistingNodeId}, new: {NewNodeId}). Keeping the one with the node identifier of the property, or else the smaller NodeId.",
                property.Subject.GetType().Name, property.Name, existingNodeId, nodeId);
            if (IsPreferredNode(property.TryGetRegisteredProperty(), nodeId, existingNodeId, nodeId.CompareTo(existingNodeId) < 0))
            {
                _pendingClaims[index] = (property, nodeId);
            }
        }
    }

    /// <summary>
    /// Whether a node replaces another one that was found for the same property. The one with the node identifier of
    /// the property wins. If both or none have it, <paramref name="isPreferredOtherwise"/> decides.
    /// </summary>
    public bool IsPreferredNode(RegisteredSubjectProperty? property, NodeId nodeId, NodeId existingNodeId, bool isPreferredOtherwise)
    {
        if (property is null ||
            !_configuration.Mapper.TryGetMapping(property, _source.RootSubject, out var mapping) ||
            mapping.NodeIdentifier is null)
        {
            return isPreferredOtherwise;
        }

        var namespaceUri = mapping.NodeNamespaceUri ?? _configuration.DefaultNamespaceUri;
        var isIdentified = IsIdentified(nodeId);
        return isIdentified == IsIdentified(existingNodeId) ? isPreferredOtherwise : isIdentified;

        bool IsIdentified(NodeId candidate) =>
            mapping.NodeIdentifier == candidate.Identifier.ToString() &&
            (namespaceUri is null || namespaceUri == Session.NamespaceUris.GetString(candidate.NamespaceIndex));
    }

    /// <summary>
    /// Queues a property binding that <see cref="Commit"/> applies deepest level first through
    /// <c>SetValueFromSource</c>. On rollback, the entry is discarded.
    /// </summary>
    /// <param name="property">The property to bind.</param>
    /// <param name="expectedValue">
    /// The value that the property held before the children that <paramref name="value"/> is made of were read. The
    /// binding is skipped when the property holds another one by then.
    /// </param>
    /// <param name="value">The value to bind.</param>
    public void QueueBinding(RegisteredSubjectProperty property, object? expectedValue, object? value)
    {
        _pendingBindings.Add((property, expectedValue, value));
    }

    /// <summary>
    /// Registers a newly constructed subject and adds the discovering parent's context as fallback
    /// so the subject can resolve services (registry, interceptors) during discovery.
    /// <see cref="Dispose"/> undoes it for every staged subject that nothing references.
    /// </summary>
    /// <remarks>
    /// The link is keyed to the discovering parent and must not be re-keyed to the binding parent,
    /// which creates a delegation cycle. The reasoning is in docs/design/opcua-client-loader.md.
    /// </remarks>
    public void RegisterStagedSubject(IInterceptorSubject subject, IInterceptorSubjectContext parentContext)
    {
        // Recorded first and kept on a throw: AddFallbackContext publishes the link before its
        // attach handlers run, so a throw can still leave a link that Dispose must remove.
        _stagedSubjects.Add((subject, parentContext));
        subject.Context.AddFallbackContext(parentContext);
    }

    /// <summary>
    /// Commits the load: claims source ownership for every queued property, then applies the
    /// queued bindings deepest level first. Claims run first so an observer that sees a new child
    /// appear finds all of the child's leaves already source-owned. A queued claim whose subject
    /// the application detached during the load is dropped, and so is a binding of a property that
    /// the application has set since.
    /// </summary>
    /// <remarks>
    /// If anything throws, the claims this call established are released while ownership from a
    /// previous load is kept, the bindings this call applied are restored in reverse order unless
    /// the property has been re-set since, and <see cref="MonitoredItems"/> is cleared before the
    /// exception is rethrown.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// The application detached a parent of a subject that another parent shares, so the load has to be repeated.
    /// </exception>
    public void Commit()
    {
        var committedClaims = new List<PropertyReference>(_pendingClaims.Count);
        var appliedBindings = new List<(RegisteredSubjectProperty Property, object? PreviousValue, object? AssignedValue)>(_pendingBindings.Count);
        try
        {
            ThrowIfASharedSubjectWasDetached();

            foreach (var (property, nodeId) in _pendingClaims)
            {
                // A detach releases the claims of its subject under the same lock, so none is made after that.
                var isAlreadyOwned = false;
                var isClaimed = false;
                var isRegistered = TryRunWhileRegistered(property.Subject, _ =>
                {
                    isAlreadyOwned = property.TryGetSource(out var existingSource) && ReferenceEquals(existingSource, _source);
                    isClaimed = _source.Ownership.ClaimSource(property);
                    if (isClaimed)
                    {
                        property.SetPropertyData(_source.OpcUaNodeIdKey, nodeId);
                    }
                });

                if (isClaimed && !isAlreadyOwned)
                {
                    // Ownership of an earlier load must survive the rollback below.
                    committedClaims.Add(property);
                }

                if (isClaimed && property.TryGetRegisteredProperty() is { } registeredProperty)
                {
                    MonitoredItems.Add(MonitoredItemFactory.Create(_configuration, nodeId, registeredProperty, _source.RootSubject));
                }
                else if (isRegistered && !isClaimed && !CancellationToken.IsCancellationRequested)
                {
                    // Not logged on a disposal, which cancels before it disposes the ownership, which then rejects every claim.
                    _logger.LogError(
                        "Property {Subject}.{Property} already owned by another source. Skipping OPC UA monitoring.",
                        property.Subject.GetType().Name, property.Name);
                }
            }

            // Bindings are queued top-down as levels are discovered. Applying deepest first keeps a
            // subject unreachable from the root until its own subtree is bound.
            for (var i = _pendingBindings.Count - 1; i >= 0; i--)
            {
                var (property, expectedValue, value) = _pendingBindings[i];

                // Compared here and not once before, because an application can also react to an earlier claim or binding.
                if (!IsSameValue(property.GetValue(), expectedValue))
                {
                    _logger.LogWarning(
                        "Keeping the value that the application set for {Subject}.{Property} during the load. Subjects in it that the load does not know are not monitored.",
                        property.Subject.GetType().Name, property.Name);
                    continue;
                }

                appliedBindings.Add((property, expectedValue, value));
                property.SetValueFromSource(_source, null, null, value);
            }

            // Again, for a detach during the commit.
            ThrowIfASharedSubjectWasDetached();
        }
        catch
        {
            foreach (var property in committedClaims)
            {
                try { _source.Ownership.ReleaseSource(property); }
                catch (Exception releaseException)
                {
                    _logger.LogWarning(releaseException,
                        "Failed to release source ownership for {Subject}.{Property} during Commit rollback.",
                        property.Subject.GetType().Name, property.Name);
                }
            }

            // A property that no longer holds this load's value was re-set by the application
            // since the write, and that value wins over the pre-load one.
            for (var i = appliedBindings.Count - 1; i >= 0; i--)
            {
                var (property, previousValue, assignedValue) = appliedBindings[i];
                if (!ReferenceEquals(property.GetValue(), assignedValue))
                {
                    continue;
                }

                try { property.SetValueFromSource(_source, null, null, previousValue); }
                catch (Exception restoreException)
                {
                    _logger.LogWarning(restoreException,
                        "Failed to restore {Subject}.{Property} during Commit rollback.",
                        property.Subject.GetType().Name, property.Name);
                }
            }

            MonitoredItems.Clear();
            throw;
        }
    }

    // A collection of a value type, such as ImmutableArray, is boxed anew by every read.
    private static bool IsSameValue(object? value, object? other) =>
        ReferenceEquals(value, other) || (value is ValueType && value.Equals(other));

    /// <summary>
    /// Throws if a subject lost its registration with the parent that found it while another parent is to hold it too.
    /// </summary>
    private void ThrowIfASharedSubjectWasDetached()
    {
        // Bound anyway it would stay unregistered below the other parent, and every later load would skip it.
        foreach (var (subject, property) in _sharedSubjects)
        {
            if (subject.TryGetRegisteredSubject() is null && property.Subject.TryGetRegisteredSubject() is not null)
            {
                throw new InvalidOperationException(
                    $"The subject for '{property.Subject.GetType().Name}.{property.Name}' was detached with another parent during the load, which has to be repeated.");
            }
        }
    }

    public void Dispose()
    {
        // Only a staged subject that nothing references is shed: every one after a failure, and after a commit the ones
        // that the application kept from being bound. Deepest first; a subject bound to one that is shed is detached
        // with it. The reasoning is in docs/design/opcua-client-loader.md.
        for (var i = _stagedSubjects.Count - 1; i >= 0; i--)
        {
            var (subject, parentContext) = _stagedSubjects[i];

            // Under the lifecycle lock, since the application can attach the subject at any time.
            var isAttached = _lifecycle.TryRunWhileAttached(subject, () =>
            {
                if (subject.GetReferenceCount() == 0)
                {
                    DetachStagedSubject(subject, parentContext);
                }
            });

            if (!isAttached)
            {
                subject.Context.RemoveFallbackContext(parentContext);
            }
        }

        // The claims of a shed subject are released by its detach.
        MonitoredItems.RemoveAll(item => !((RegisteredSubjectProperty)item.Handle!).Reference.TryGetSource(out _));
    }

    private void DetachStagedSubject(IInterceptorSubject subject, IInterceptorSubjectContext parentContext)
    {
        try
        {
            // A parent that was detached reaches the registry no more, so its staged child would stay registered.
            if (subject.TryGetRegisteredSubject() is null)
            {
                var rootContext = _source.RootSubject.Context;
                subject.Context.AddFallbackContext(rootContext);
                subject.Context.RemoveFallbackContext(rootContext);
            }

            subject.Context.RemoveFallbackContext(parentContext);
        }
        catch (Exception exception)
        {
            // Neither strands the other staged subjects nor hides the exception of the load.
            _logger.LogWarning(exception,
                "Failed to detach staged subject {Subject} from its parent context.",
                subject.GetType().Name);
        }
    }
}
