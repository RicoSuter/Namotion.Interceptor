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
/// The state of one load: discovery queues claims and bindings, <see cref="Commit"/> applies them, and
/// <see cref="Dispose"/> sheds the staged subjects that nothing references. The reasoning is in
/// docs/design/opcua-client-loader.md.
/// </summary>
internal sealed class OpcUaLoadContext : IDisposable
{
    private readonly OpcUaSubjectClientSource _source;
    private readonly OpcUaClientConfiguration _configuration;
    private readonly IInterceptorSubjectContext _graphContext = InterceptorSubjectContext.Create();
    private readonly LifecycleInterceptor _lifecycle;
    private readonly ILogger _logger;
    private readonly Dictionary<NodeId, IReadOnlyList<ReferenceDescription>> _browseCache = new();
    private readonly OrderedDictionary<PropertyReference, NodeId> _pendingClaims = new(PropertyReference.Comparer);
    private readonly List<(RegisteredSubjectProperty Property, object? ExpectedValue, object? Value)> _pendingBindings = new();
    private readonly List<(IInterceptorSubject Subject, IInterceptorSubjectContext ParentContext)> _stagedSubjects = new();
    private readonly Dictionary<NodeId, IInterceptorSubject> _subjectsByNodeId = new();
    private readonly Dictionary<IInterceptorSubject, NodeId> _nodeIdsBySubject = new(ReferenceEqualityComparer.Instance);
    private readonly List<(IInterceptorSubject Subject, PropertyReference Property)> _reusedSubjects = new();
    private readonly List<(IInterceptorSubject Subject, PropertyReference Property)> _sharedSubjects = new();
    private readonly HashSet<IInterceptorSubject> _subjectsWithoutServices = new(ReferenceEqualityComparer.Instance);

    public OpcUaLoadContext(
        ISession session,
        OpcUaSubjectClientSource source,
        OpcUaClientConfiguration configuration,
        ILogger logger,
        bool isRepeat,
        CancellationToken cancellationToken)
    {
        Session = session;
        _source = source;
        _configuration = configuration;
        _logger = logger;
        IsRepeat = isRepeat;
        CancellationToken = cancellationToken;

        // The root subject reaches these services no more once it or an ancestor is detached.
        foreach (var service in source.RootSubject.Context.GetServices<object>())
        {
            _graphContext.AddService(service);
        }
        _lifecycle = _graphContext.TryGetLifecycleInterceptor()!; // Null only if the root subject is detached already.
    }

    /// <summary>
    /// Gets whether the root subject is in the graph. The application can detach it at any time.
    /// </summary>
    public bool IsRootAttached => _lifecycle is not null && _source.RootSubject.TryGetRegisteredSubject() is not null;

    /// <summary>
    /// Gets whether a commit had to be repeated and none has succeeded since. <see cref="Commit"/> then keeps its result.
    /// </summary>
    public bool IsRepeat { get; private set; }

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

    /// <summary>
    /// Browses the nodes that this load has not browsed yet, and returns the children of every node browsed so far.
    /// A node whose browse did not complete is missing.
    /// </summary>
    public async Task<IReadOnlyDictionary<NodeId, IReadOnlyList<ReferenceDescription>>> BrowseAsync(IEnumerable<NodeId> nodeIds)
    {
        var results = await Session.BrowseNodesAsync(
            nodeIds.Where(nodeId => !_browseCache.ContainsKey(nodeId)),
            _configuration.MaxReferencesPerNode,
            _logger,
            CancellationToken).ConfigureAwait(false);

        foreach (var (nodeId, references) in results)
        {
            _browseCache[nodeId] = references;
        }

        return _browseCache;
    }

    /// <summary>
    /// Records the subject of a node, unless the load already found one for it.
    /// </summary>
    public void AddSubject(NodeId nodeId, IInterceptorSubject subject)
    {
        _subjectsByNodeId.TryAdd(nodeId, subject);
        _nodeIdsBySubject.TryAdd(subject, nodeId);
    }

    /// <summary>
    /// Returns the subject that <paramref name="property"/> already holds for the node, or null if there is none or
    /// the load uses it for another node, because a subject can represent only one.
    /// </summary>
    public IInterceptorSubject? TryReuseSubject(IInterceptorSubject? existingSubject, NodeId nodeId, PropertyReference property)
    {
        if (existingSubject is null ||
            (_nodeIdsBySubject.TryGetValue(existingSubject, out var usedNodeId) && usedNodeId != nodeId))
        {
            return null;
        }

        if (existingSubject.TryGetRegisteredSubject() is null)
        {
            LinkToRoot(existingSubject, property);
        }

        _reusedSubjects.Add((existingSubject, property));
        return existingSubject;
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
        if (IsRepeat)
        {
            // Kept even if the parent that found the subject is detached, so the subject needs its services from this one.
            _reusedSubjects.Add((subject, property));
        }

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
        if (!_pendingClaims.TryAdd(property, nodeId) && _pendingClaims[property] is var existingNodeId && existingNodeId != nodeId)
        {
            _logger.LogWarning(
                "Duplicate claim for {Subject}.{Property} with different NodeId (existing: {ExistingNodeId}, new: {NewNodeId}). Keeping the one with the node identifier of the property, or else the smaller NodeId.",
                property.Subject.GetType().Name, property.Name, existingNodeId, nodeId);
            if (IsPreferredNode(property.TryGetRegisteredProperty(), nodeId, existingNodeId, nodeId.CompareTo(existingNodeId) < 0))
            {
                _pendingClaims[property] = nodeId;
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
    /// The application detached a parent of a subject that another parent shares, or a subject that was removed for a
    /// while during the commit, so the load has to be repeated. Not thrown for a repeat.
    /// </exception>
    public void Commit()
    {
        var committedClaims = new List<PropertyReference>(_pendingClaims.Count);
        var appliedBindings = new List<(RegisteredSubjectProperty Property, object? PreviousValue, object? AssignedValue)>(_pendingBindings.Count);
        try
        {
            RepeatIfASharedSubjectWasDetached();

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
                if (!ReferenceEquals(property.GetValue(), expectedValue))
                {
                    _logger.LogWarning(
                        "Keeping the value that the application set for {Subject}.{Property} during the load. Subjects in it that the load does not know are not monitored.",
                        property.Subject.GetType().Name, property.Name);
                    continue;
                }

                appliedBindings.Add((property, expectedValue, value));
                Bind(property, value);
            }

            LinkReusedSubjects();

            // Again, for a detach during the commit.
            RepeatIfASharedSubjectWasDetached();
            RepeatIfASubjectWasRemovedForAWhile();
            IsRepeat = false;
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

                try { Restore(property, previousValue); }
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

    private void Bind(RegisteredSubjectProperty property, object? value)
    {
        // The lifecycle would not see the write otherwise.
        LinkIfWithoutServices(property.Subject);
        property.SetValueFromSource(_source, null, null, value);

        // Again, because the write itself or the application can have taken the services away since.
        LinkIfWithoutServices(property.Subject);
    }

    private void Restore(RegisteredSubjectProperty property, object? value)
    {
        // The lifecycle has to see this write for an attached subject outside of the model as well, such as a new one
        // whose parent was released first. What the subject held would stay registered otherwise. The link is removed
        // when the last property releases the subject, or by Dispose.
        if (property.Subject.TryGetRegisteredSubject() is null)
        {
            _lifecycle.TryRunWhileAttached(property.Subject, () => property.Subject.Context.AddFallbackContext(_graphContext));
        }

        property.SetValueFromSource(_source, null, null, value);
    }

    private void LinkIfWithoutServices(IInterceptorSubject subject)
    {
        // What stays without services after the links is not in the model any more, and is recorded at once, so that a
        // removed subtree costs one pass only.
        if (subject.TryGetRegisteredSubject() is null && !_subjectsWithoutServices.Contains(subject))
        {
            LinkReusedSubjects();
            _subjectsWithoutServices.UnionWith(_reusedSubjects.Select(entry => entry.Subject)
                .Concat(_stagedSubjects.Select(entry => entry.Subject))
                .Where(candidate => candidate.TryGetRegisteredSubject() is null));
        }
    }

    private void LinkReusedSubjects()
    {
        // In the order of discovery, so that a parent is linked before its children are checked.
        foreach (var (subject, property) in _reusedSubjects)
        {
            if (subject.TryGetRegisteredSubject() is null)
            {
                LinkToRoot(subject, property);
            }
        }
    }

    /// <summary>
    /// Links a subject that no longer reaches the registry to the context of the root subject, if the property still
    /// holds it. In a cyclic graph a write can leave a subject of the model with the context of a parent that only a
    /// cycle outside of the model still holds. The reasoning is in docs/design/opcua-client-loader.md.
    /// </summary>
    private void LinkToRoot(IInterceptorSubject subject, PropertyReference property)
    {
        _lifecycle.TryRunWhileAttached(subject, () =>
        {
            // Not one that the application detached.
            if (property.TryGetRegisteredProperty()?.Children.Any(child => ReferenceEquals(child.Subject, subject)) == true)
            {
                subject.Context.AddFallbackContext(_source.RootSubject.Context);
            }
        });
    }

    // A subject that lost its registration with the parent that found it while another parent is to hold it too. Bound
    // anyway it would stay unregistered below the other parent, and every later load would skip it.
    private void RepeatIfASharedSubjectWasDetached() => RepeatOnceIfAny(
        _sharedSubjects
            .Where(entry => entry.Subject.TryGetRegisteredSubject() is null && entry.Property.Subject.TryGetRegisteredSubject() is not null)
            .Select(entry => entry.Subject),
        "detached with another parent");

    // The lifecycle did not see what the commit wrote to such a subject meanwhile, and no later load would write it again.
    private void RepeatIfASubjectWasRemovedForAWhile() => RepeatOnceIfAny(
        _subjectsWithoutServices.Where(subject => subject.TryGetRegisteredSubject() is not null),
        "removed from the model and added again");

    private void RepeatOnceIfAny(IEnumerable<IInterceptorSubject> subjects, string reason)
    {
        var nodeIds = string.Join(", ", subjects
            .Distinct<IInterceptorSubject>(ReferenceEqualityComparer.Instance)
            .Select(subject => _nodeIdsBySubject.GetValueOrDefault(subject)));
        if (nodeIds.Length == 0)
        {
            return;
        }

        if (!IsRepeat)
        {
            IsRepeat = true;
            throw new InvalidOperationException(
                $"The application changed the model during the load, which has to be repeated. The subjects of these nodes were {reason}: {nodeIds}");
        }

        // Once only: a handler that reacts to each load in the same way would keep the client from ever connecting.
        _logger.LogWarning(
            "The application changed the model during the load again, which is not repeated any more. The subjects of these nodes were {Reason} and may not be monitored, nor may subjects below them: {NodeIds}",
            reason, nodeIds);
    }

    public void Dispose()
    {
        // Only a staged subject that nothing references is shed: every one after a failure, and after a commit the ones
        // that the application kept from being bound. A subject bound to one that is shed is detached with it. The
        // reasoning is in docs/design/opcua-client-loader.md.
        foreach (var (subject, parentContext) in _stagedSubjects)
        {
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
                subject.Context.RemoveFallbackContext(_graphContext);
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
                subject.Context.AddFallbackContext(_graphContext);
            }

            // The parent first: in a cyclic graph its context can lead back to the subject, and without the other link no
            // service could be resolved through that cycle.
            subject.Context.RemoveFallbackContext(parentContext);
            subject.Context.RemoveFallbackContext(_graphContext);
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
