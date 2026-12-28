using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Connectors;
using Namotion.Interceptor.OpcUa.Mapping;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking.Lifecycle;
using Opc.Ua;
using Opc.Ua.Client;

namespace Namotion.Interceptor.OpcUa.Client;

internal class OpcUaSubjectLoader
{
    private const uint NodeClassMask = (uint)NodeClass.Variable | (uint)NodeClass.Object;

    private readonly IInterceptorSubject _subject;
    private readonly OpcUaClientConfiguration _configuration;
    private readonly ILogger _logger;
    private readonly SourceOwnershipManager _ownership;
    private readonly OpcUaSubjectClientSource _source;
    private readonly LifecycleInterceptor _lifecycle;

    public OpcUaSubjectLoader(
        IInterceptorSubject subject,
        OpcUaClientConfiguration configuration,
        SourceOwnershipManager ownership,
        OpcUaSubjectClientSource source,
        ILogger logger)
    {
        _subject = subject;
        _configuration = configuration;
        _ownership = ownership;
        _source = source;
        _lifecycle = subject.Context.TryGetLifecycleInterceptor()!; // Required by the ownership manager.
        _logger = logger;
    }

    /// <summary>
    /// Finds the node at the configured root path below the Objects folder, or the Objects folder without a path.
    /// </summary>
    /// <exception cref="InvalidOperationException">The server did not return a node of the path.</exception>
    public async Task<ReferenceDescription> GetRootNodeAsync(ISession session, CancellationToken cancellationToken)
    {
        var node = new ReferenceDescription
        {
            NodeId = new ExpandedNodeId(ObjectIds.ObjectsFolder),
            BrowseName = new QualifiedName("Objects", 0)
        };

        foreach (var name in _configuration.RootPath ?? [])
        {
            var nodeId = ExpandedNodeId.ToNodeId(node.NodeId, session.NamespaceUris);
            var references = await BrowseNodeAsync(nodeId, session, cancellationToken).ConfigureAwait(false);

            // Fails the connect, which is retried with a full load: a reconnect only restores what the first load found.
            node = references.FirstOrDefault(reference => reference.BrowseName.Name == name) ??
                throw new InvalidOperationException(
                    $"The OPC UA server returned no node '{name}' of the root path '{string.Join('/', _configuration.RootPath!)}'.");
        }

        return node;
    }

    public async Task<IReadOnlyList<MonitoredItem>> LoadSubjectAsync(
        IInterceptorSubject subject,
        ReferenceDescription node,
        ISession session,
        CancellationToken cancellationToken)
    {
        var discoveredNodes = new List<(PropertyReference Property, NodeId NodeId)>();
        var loadedSubjects = new HashSet<IInterceptorSubject>(System.Collections.Generic.ReferenceEqualityComparer.Instance);
        var subjectsByNodeId = new Dictionary<NodeId, IInterceptorSubject>();
        await LoadSubjectAsync(subject, node, session, discoveredNodes, loadedSubjects, subjectsByNodeId, cancellationToken).ConfigureAwait(false);

        // Claimed only now, because a detach releases the claims: a subject that is detached and attached again while
        // the load browses would otherwise lose the ones it already had.
        return ClaimProperties(discoveredNodes, cancellationToken);
    }

    private async Task LoadSubjectAsync(IInterceptorSubject subject,
        ReferenceDescription node,
        ISession session,
        List<(PropertyReference Property, NodeId NodeId)> discoveredNodes,
        HashSet<IInterceptorSubject> loadedSubjects,
        Dictionary<NodeId, IInterceptorSubject> subjectsByNodeId,
        CancellationToken cancellationToken)
    {
        var registeredSubject = subject.TryGetRegisteredSubject();
        if (registeredSubject is null || !loadedSubjects.Add(subject))
        {
            return;
        }

        var nodeId = ExpandedNodeId.ToNodeId(node.NodeId, session.NamespaceUris);
        var nodeReferences = await BrowseNodeAsync(nodeId, session, cancellationToken).ConfigureAwait(false);
        var distinctReferences = DistinctByResolvedNodeId(nodeReferences, session);

        foreach (var (nodeReference, resolvedNodeId) in distinctReferences)
        {
            var property = await FindSubjectPropertyAsync(registeredSubject, nodeReference, session, cancellationToken).ConfigureAwait(false);
            if (property is null)
            {
                var dynamicPropertyName = nodeReference.BrowseName.Name;

                var propertyExists = false;
                foreach (var childProperty in registeredSubject.Properties)
                {
                    if (childProperty.Name == dynamicPropertyName)
                    {
                        propertyExists = true;
                        break;
                    }
                }

                if (propertyExists)
                {
                    continue;
                }

                var addAsDynamic = _configuration.ShouldAddDynamicProperty is not null &&
                    await _configuration.ShouldAddDynamicProperty(nodeReference, cancellationToken).ConfigureAwait(false);

                if (!addAsDynamic)
                {
                    continue;
                }

                // Infer CLR type from OPC UA variable metadata if possible
                var inferredType = await _configuration.TypeResolver!.TryGetTypeForNodeAsync(session, nodeReference, cancellationToken).ConfigureAwait(false);
                if (inferredType is null)
                {
                    _logger.LogWarning(
                        "Could not infer type for dynamic property '{PropertyName}' (NodeId: {NodeId}). Skipping property.",
                        dynamicPropertyName, nodeReference.NodeId);

                    continue;
                }

                var attributes = _configuration.TypeResolver!.GetDynamicPropertyAttributes(nodeReference, session);
                object? value = null;
                property = TryAddProperty(subject, currentSubject => currentSubject.AddProperty(
                    dynamicPropertyName,
                    inferredType,
                    _ => value,
                    (_, o) => value = o,
                    attributes));

                if (property is null)
                {
                    continue;
                }
            }

            // Resolve the mapping once; a null mapping means the property is not exposed (the old
            // ResolvePropertyName returned null in exactly that case). The reference branch reuses
            // it for the NodeClass check instead of resolving the same property a second time.
            if (_configuration.Mapper.TryGetMapping(property, _subject, out var mapping))
            {
                if (property.IsSubjectReference)
                {
                    // Check if this should be treated as a VariableNode
                    if (mapping.NodeClass == Mapping.OpcUaNodeClass.Variable)
                    {
                        await LoadVariableNodeForSubjectAsync(property, resolvedNodeId, session, discoveredNodes, cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        await LoadSubjectReferenceAsync(property, nodeReference, resolvedNodeId, session, discoveredNodes, loadedSubjects, subjectsByNodeId, cancellationToken).ConfigureAwait(false);
                    }
                }
                else if (property.IsSubjectCollection)
                {
                    await LoadSubjectCollectionAsync(property, resolvedNodeId, discoveredNodes, session, loadedSubjects, subjectsByNodeId, cancellationToken).ConfigureAwait(false);
                }
                else if (property.IsSubjectDictionary)
                {
                    await LoadSubjectDictionaryAsync(property, resolvedNodeId, discoveredNodes, session, loadedSubjects, subjectsByNodeId, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    discoveredNodes.Add((property.Reference, resolvedNodeId));
                    var visitedNodes = new HashSet<NodeId>();
                    await LoadAttributeNodesAsync(property, resolvedNodeId, session, discoveredNodes, visitedNodes, cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }

    private async Task LoadAttributeNodesAsync(
        RegisteredSubjectProperty property,
        NodeId parentNodeId,
        ISession session,
        List<(PropertyReference Property, NodeId NodeId)> discoveredNodes,
        HashSet<NodeId> visitedNodes,
        CancellationToken cancellationToken)
    {
        // Guard against cycles in OPC UA hierarchy
        if (!visitedNodes.Add(parentNodeId))
            return;

        // Browse children of the variable node
        var rawChildNodes = await BrowseNodeAsync(parentNodeId, session, cancellationToken).ConfigureAwait(false);
        var childNodes = DistinctByResolvedNodeId(rawChildNodes, session);

        var processedBrowseNames = new HashSet<string>();

        // First pass: match known attributes from C# model
        foreach (var attribute in property.Attributes)
        {
            if (!_configuration.Mapper.TryGetMapping(attribute, _subject, out var mapping))
                continue;

            var attributeBrowseName = mapping.BrowseName ?? attribute.BrowseName;
            NodeId? matchingNodeId = null;
            foreach (var (childNode, childNodeId) in childNodes)
            {
                if (childNode.BrowseName.Name == attributeBrowseName)
                {
                    matchingNodeId = childNodeId;
                    break;
                }
            }

            if (matchingNodeId is null)
                continue;

            processedBrowseNames.Add(attributeBrowseName);
            discoveredNodes.Add((attribute.Reference, matchingNodeId));

            // Recursive: attributes can have attributes
            await LoadAttributeNodesAsync(attribute, matchingNodeId, session, discoveredNodes, visitedNodes, cancellationToken).ConfigureAwait(false);
        }

        // Second pass: add dynamic attributes (same pattern as ShouldAddDynamicProperty)
        foreach (var (childNode, childNodeId) in childNodes)
        {
            if (childNode.NodeClass != NodeClass.Variable)
                continue;

            var browseName = childNode.BrowseName.Name;
            if (!processedBrowseNames.Add(browseName))
                continue;

            // Safety net for name collisions: a lifecycle handler from another source (e.g. an application
            // handler that turns a .NET attribute into a registry attribute) may have registered a registry attribute under the same key as a standard
            // OPC UA browse-name child (e.g. Server.ServerStatus.State). Skip rather than crash on
            // duplicate AddAttribute; the existing registration wins.
            if (property.TryGetAttribute(browseName) is not null)
            {
                _logger.LogWarning(
                    "Skipping OPC UA child '{AttributeName}' on '{PropertyName}' (parent {ParentNodeId}, child {ChildNodeId}): an attribute with this name was already registered by another source (e.g. a lifecycle handler).",
                    browseName, property.Name, parentNodeId, childNode.NodeId);
                continue;
            }

            var addAsDynamic = _configuration.ShouldAddDynamicAttribute is not null &&
                await _configuration.ShouldAddDynamicAttribute(childNode, cancellationToken).ConfigureAwait(false);
            if (!addAsDynamic)
                continue;

            var inferredType = await _configuration.TypeResolver!.TryGetTypeForNodeAsync(session, childNode, cancellationToken).ConfigureAwait(false);
            if (inferredType is null)
            {
                _logger.LogWarning(
                    "Could not infer type for dynamic attribute '{AttributeName}' on property '{PropertyName}' (NodeId: {NodeId}). Skipping attribute.",
                    browseName, property.Name, childNode.NodeId);
                continue;
            }

            // Same closure pattern as dynamic properties
            var attributes = _configuration.TypeResolver!.GetDynamicPropertyAttributes(childNode, session);
            object? value = null;
            var dynamicAttribute = TryAddProperty(property.Subject, currentSubject => currentSubject.TryGetProperty(property.Name)?.AddAttribute(
                browseName,
                inferredType,
                _ => value,
                (_, o) => value = o,
                attributes));

            if (dynamicAttribute is null)
                continue;

            discoveredNodes.Add((dynamicAttribute.Reference, childNodeId));

            // Recursive with cycle detection
            await LoadAttributeNodesAsync(dynamicAttribute, childNodeId, session, discoveredNodes, visitedNodes, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Adds a property to the current registration of the subject, or returns null if the subject is detached.
    /// </summary>
    private RegisteredSubjectProperty? TryAddProperty(
        IInterceptorSubject subject, Func<RegisteredSubject, RegisteredSubjectProperty?> addProperty)
    {
        // Added to a registration that a detach and attach replaced meanwhile, the property would stay unregistered on
        // the subject, and every later load would fail to add it again.
        RegisteredSubjectProperty? property = null;
        _lifecycle.TryRunWhileAttached(subject, () =>
        {
            property = addProperty(subject.TryGetRegisteredSubject()!);
        });

        return property;
    }

    private async Task LoadSubjectReferenceAsync(RegisteredSubjectProperty property,
        ReferenceDescription nodeReference,
        NodeId nodeId,
        ISession session,
        List<(PropertyReference Property, NodeId NodeId)> discoveredNodes,
        HashSet<IInterceptorSubject> loadedSubjects,
        Dictionary<NodeId, IInterceptorSubject> subjectsByNodeId,
        CancellationToken cancellationToken)
    {
        if (subjectsByNodeId.TryGetValue(nodeId, out var reusedSubject))
        {
            // The cache wins over property.Children: if a sibling reference loaded earlier in
            // this call already bound a subject to this NodeId, every other property pointing
            // at the same node must resolve to that same instance to preserve DAG identity.
            property.SetValueFromSource(_source, null, null, reusedSubject);

            // Already loaded, unless the property it was found at first was detached by then.
            await LoadSubjectAsync(reusedSubject, nodeReference, session, discoveredNodes, loadedSubjects, subjectsByNodeId, cancellationToken).ConfigureAwait(false);
            return;
        }

        // Read from the current registration: a detach clears the children of this one for good.
        if (property.Reference.TryGetRegisteredProperty()?.Children is not { } existingChildren)
        {
            return;
        }

        var existingChild = existingChildren.IsEmpty ? default : existingChildren[0];
        var isNewSubject = existingChild.Subject is null;
        var subjectToLoad = existingChild.Subject
            ?? await _configuration.SubjectFactory.CreateSubjectAsync(property, nodeReference, session, cancellationToken).ConfigureAwait(false);

        // Pre-attached children participate in the dedup cache too: any later sibling
        // resolving to the same NodeId will route to this instance via the cache-hit
        // branch above, rather than creating a parallel subject.
        subjectsByNodeId.TryAdd(nodeId, subjectToLoad);

        // Assigned before it is loaded, so that the parent alone attaches it: a child of a parent that was detached
        // meanwhile is not registered, which skips its load.
        if (isNewSubject)
        {
            property.SetValueFromSource(_source, null, null, subjectToLoad);
        }

        await LoadSubjectAsync(subjectToLoad, nodeReference, session, discoveredNodes, loadedSubjects, subjectsByNodeId, cancellationToken).ConfigureAwait(false);
    }

    private async Task LoadSubjectCollectionAsync(RegisteredSubjectProperty property,
        NodeId childNodeId,
        List<(PropertyReference Property, NodeId NodeId)> discoveredNodes,
        ISession session,
        HashSet<IInterceptorSubject> loadedSubjects,
        Dictionary<NodeId, IInterceptorSubject> subjectsByNodeId,
        CancellationToken cancellationToken)
    {
        var rawChildNodes = await BrowseNodeAsync(childNodeId, session, cancellationToken).ConfigureAwait(false);
        var childNodes = DistinctByResolvedNodeId(rawChildNodes, session);

        if (property.Reference.TryGetRegisteredProperty()?.Children is not { } existingChildren)
        {
            return;
        }

        var childCount = childNodes.Count;
        var children = new List<(ReferenceDescription Node, IInterceptorSubject Subject)>(childCount);

        for (var i = 0; i < childCount; i++)
        {
            var (childNode, nodeId) = childNodes[i];
            var childSubject = i < existingChildren.Length ? existingChildren[i].Subject : null;

            if (childSubject is null)
            {
                subjectsByNodeId.TryGetValue(nodeId, out childSubject);
            }

            childSubject ??= await _configuration.SubjectFactory.CreateCollectionSubjectAsync(
                property, childNode, i, session, cancellationToken).ConfigureAwait(false);

            subjectsByNodeId.TryAdd(nodeId, childSubject);

            children.Add((childNode, childSubject));
        }

        var collection = DefaultSubjectFactory.Instance
            .CreateSubjectCollection(property.Type, children.Select(c => c.Subject));

        property.SetValueFromSource(_source, null, null, collection);

        // TODO(perf): Consider parallelizing child subject loading with Task.WhenAll.
        // Requires making discoveredNodes and loadedSubjects thread-safe (e.g., ConcurrentBag, ConcurrentHashSet).
        foreach (var child in children)
        {
            await LoadSubjectAsync(child.Subject, child.Node, session, discoveredNodes, loadedSubjects, subjectsByNodeId, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task LoadSubjectDictionaryAsync(
        RegisteredSubjectProperty property,
        NodeId childNodeId,
        List<(PropertyReference Property, NodeId NodeId)> discoveredNodes,
        ISession session,
        HashSet<IInterceptorSubject> loadedSubjects,
        Dictionary<NodeId, IInterceptorSubject> subjectsByNodeId,
        CancellationToken cancellationToken)
    {
        var rawChildNodes = await BrowseNodeAsync(childNodeId, session, cancellationToken).ConfigureAwait(false);
        var childNodes = DistinctByResolvedNodeId(rawChildNodes, session);
        if (property.Reference.TryGetRegisteredProperty()?.Children is not { } currentChildren)
        {
            return;
        }

        var existingChildren = currentChildren.ToDictionary(c => c.Index!, c => c.Subject);
        var entries = new Dictionary<object, IInterceptorSubject>();
        var nodesByKey = new Dictionary<object, ReferenceDescription>();

        foreach (var (childNode, nodeId) in childNodes)
        {
            var key = childNode.BrowseName.Name; // Use BrowseName as dictionary key
            var childSubject = existingChildren.GetValueOrDefault(key);

            if (childSubject is null)
            {
                subjectsByNodeId.TryGetValue(nodeId, out childSubject);
            }

            childSubject ??= await _configuration.SubjectFactory.CreateCollectionSubjectAsync(
                property, childNode, key, session, cancellationToken).ConfigureAwait(false);

            subjectsByNodeId.TryAdd(nodeId, childSubject);

            entries[key] = childSubject;
            nodesByKey[key] = childNode;
        }

        var dictionary = DefaultSubjectFactory.Instance.CreateSubjectDictionary(property.Type, entries);
        property.SetValueFromSource(_source, null, null, dictionary);

        foreach (var entry in entries)
        {
            var childNode = nodesByKey[entry.Key];
            await LoadSubjectAsync(entry.Value, childNode, session, discoveredNodes, loadedSubjects, subjectsByNodeId, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<RegisteredSubjectProperty?> FindSubjectPropertyAsync(
        RegisteredSubject registeredSubject,
        ReferenceDescription nodeReference,
        ISession session,
        CancellationToken cancellationToken)
    {
        // Use Mapper for property lookup (supports attributes, path provider, and fluent config).
        // _subject is the connected root, so path-based mappers resolve paths consistently with the
        // forward direction (which also resolves relative to _subject).
        return await _configuration.Mapper.TryGetPropertyAsync(
            new OpcUaLookupKey(nodeReference, session, _subject), registeredSubject, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Claims the discovered properties whose subject is attached and creates their monitored items.
    /// </summary>
    private List<MonitoredItem> ClaimProperties(
        List<(PropertyReference Property, NodeId NodeId)> discoveredNodes, CancellationToken cancellationToken)
    {
        var monitoredItems = new List<MonitoredItem>(discoveredNodes.Count);
        foreach (var (property, nodeId) in discoveredNodes)
        {
            // A detach releases the claims of its subject under the same lock, so none is made after that.
            var isClaimed = false;
            var isAttached = _lifecycle.TryRunWhileAttached(property.Subject, () =>
            {
                property.SetPropertyData(_source.OpcUaNodeIdKey, nodeId);
                isClaimed = _ownership.ClaimSource(property);
            });

            if (isClaimed && property.TryGetRegisteredProperty() is { } registeredProperty)
            {
                monitoredItems.Add(MonitoredItemFactory.Create(_configuration, nodeId, registeredProperty, _subject));
            }
            else if (isAttached && !isClaimed && !cancellationToken.IsCancellationRequested)
            {
                // Not logged on a disposal, which cancels before it disposes the ownership, which then rejects every claim.
                _logger.LogError(
                    "Property {Subject}.{Property} already owned by another source. Skipping OPC UA monitoring.",
                    property.Subject.GetType().Name, property.Name);
            }
        }

        return monitoredItems;
    }

    private async Task LoadVariableNodeForSubjectAsync(
        RegisteredSubjectProperty property,
        NodeId nodeId,
        ISession session,
        List<(PropertyReference Property, NodeId NodeId)> discoveredNodes,
        CancellationToken cancellationToken)
    {
        var children = property.Reference.TryGetRegisteredProperty()?.Children ?? [];
        var childSubject = (children.IsEmpty ? default : children[0]).Subject?.TryGetRegisteredSubject();
        if (childSubject == null)
        {
            return;
        }

        // Find [OpcUaValue] property and monitor the node for it
        var valuePropertyResult = childSubject.TryGetValueProperty(_configuration.Mapper, _subject);
        var valueProperty = valuePropertyResult?.Property;
        if (valueProperty != null)
        {
            discoveredNodes.Add((valueProperty.Reference, nodeId));
        }

        // Also load HasProperty children as regular variable nodes
        var rawChildNodes = await BrowseNodeAsync(nodeId, session, cancellationToken).ConfigureAwait(false);
        var childNodes = DistinctByResolvedNodeId(rawChildNodes, session);
        foreach (var (childNode, childNodeId) in childNodes)
        {
            // Find matching property in child subject (excluding the value property)
            foreach (var childProperty in childSubject.Properties)
            {
                if (childProperty == valueProperty)
                {
                    continue; // Skip the value property
                }

                var childPropertyName = childProperty.ResolvePropertyName(_configuration.Mapper, _subject);
                if (childPropertyName == childNode.BrowseName.Name)
                {
                    discoveredNodes.Add((childProperty.Reference, childNodeId));
                    break;
                }
            }
        }
    }

    // Dedup duplicate browse entries (e.g. same target via HasComponent + HasProperty).
    // Resolves each ExpandedNodeId via the session's NamespaceTable to produce a canonical
    // NodeId for the dedup key: ExpandedNodeId compares unequal when the same target is
    // expressed with NamespaceIndex vs NamespaceUri. References with an unresolvable
    // namespace URI (ToNodeId returns null) are skipped, since they cannot be addressed
    // for monitoring or further browsing.
    private List<(ReferenceDescription Reference, NodeId NodeId)> DistinctByResolvedNodeId(
        IReadOnlyCollection<ReferenceDescription> references,
        ISession session)
    {
        var seen = new HashSet<NodeId>(references.Count);
        var result = new List<(ReferenceDescription, NodeId)>(references.Count);
        foreach (var reference in references)
        {
            var nodeId = ExpandedNodeId.ToNodeId(reference.NodeId, session.NamespaceUris);
            if (nodeId is null)
            {
                _logger.LogWarning(
                    "Skipping browse reference '{BrowseName}' with unresolvable NodeId '{NodeId}': namespace URI is not registered in the session's NamespaceTable.",
                    reference.BrowseName?.Name, reference.NodeId);
                continue;
            }
            if (!seen.Add(nodeId))
            {
                continue;
            }
            result.Add((reference, nodeId));
        }
        return result;
    }

    private async Task<ReferenceDescriptionCollection> BrowseNodeAsync(
        NodeId nodeId,
        ISession session,
        CancellationToken cancellationToken)
    {
        var browseDescriptions = new BrowseDescriptionCollection
        {
            new BrowseDescription
            {
                NodeId = nodeId,
                BrowseDirection = BrowseDirection.Forward,
                ReferenceTypeId = ReferenceTypeIds.HierarchicalReferences,
                IncludeSubtypes = true,
                NodeClassMask = NodeClassMask,
                ResultMask = (uint)BrowseResultMask.All
            }
        };

        var results = new ReferenceDescriptionCollection();

        var response = await session.BrowseAsync(
            null,
            null,
            _configuration.MaxReferencesPerNode,
            browseDescriptions,
            cancellationToken).ConfigureAwait(false);

        if (response.Results.Count > 0 && StatusCode.IsGood(response.Results[0].StatusCode))
        {
            results.AddRange(response.Results[0].References);

            var continuationPoint = response.Results[0].ContinuationPoint;
            while (continuationPoint is { Length: > 0 })
            {
                var nextResponse = await session.BrowseNextAsync(
                    null, false,
                    [continuationPoint], cancellationToken).ConfigureAwait(false);

                if (nextResponse.Results.Count > 0 && StatusCode.IsGood(nextResponse.Results[0].StatusCode))
                {
                    var r0 = nextResponse.Results[0];
                    if (r0.References is { Count: > 0 } nextReferences)
                    {
                        foreach (var reference in nextReferences)
                        {
                            results.Add(reference);
                        }
                    }
                    continuationPoint = r0.ContinuationPoint;
                }
                else
                {
                    break;
                }
            }
        }

        return results;
    }
}
