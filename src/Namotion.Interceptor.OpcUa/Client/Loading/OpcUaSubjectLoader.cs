using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Connectors;
using Namotion.Interceptor.OpcUa.Mapping;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Opc.Ua;
using Opc.Ua.Client;

namespace Namotion.Interceptor.OpcUa.Client.Loading;

internal sealed class OpcUaSubjectLoader
{
    private readonly IInterceptorSubject _subject;
    private readonly OpcUaClientConfiguration _configuration;
    private readonly OpcUaSubjectClientSource _source;
    private readonly ILogger _logger;
    private readonly OpcUaAttributeLoader _attributeLoader;
    private bool _isRepeat;

    public OpcUaSubjectLoader(
        IInterceptorSubject subject,
        OpcUaClientConfiguration configuration,
        OpcUaSubjectClientSource source,
        ILogger logger)
    {
        _subject = subject;
        _configuration = configuration;
        _source = source;
        _logger = logger;
        _attributeLoader = new OpcUaAttributeLoader(subject, configuration, logger);
    }

    private readonly record struct ChildEntry(
        ReferenceDescription Reference,
        NodeId ResolvedNodeId,
        RegisteredSubjectProperty? Property);

    private readonly record struct SubjectState(
        IInterceptorSubject Subject,
        RegisteredSubject Registered,
        List<ChildEntry> ChildEntries);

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
            var browseResults = await session.BrowseNodesAsync(
                [nodeId],
                _configuration.MaxReferencesPerNode,
                _logger,
                cancellationToken).ConfigureAwait(false);

            // Fails the connect, which is retried with a full load: a reconnect only restores what the first load found.
            // A node whose browse did not complete is missing in the results, and one in a namespace that the session
            // does not know cannot be browsed.
            node = browseResults.GetValueOrDefault(nodeId)?.FirstOrDefault(reference =>
                    reference.BrowseName?.Name == name &&
                    ExpandedNodeId.ToNodeId(reference.NodeId, session.NamespaceUris) is not null) ??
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
        using var context = new OpcUaLoadContext(
            session,
            _source,
            _configuration,
            _logger,
            _isRepeat,
            cancellationToken);

        // The context of a root that is attached only from here on has no services to shed its staged subjects with.
        if (!context.IsRootAttached)
        {
            LogDetachedRoot();
            return [];
        }

        await LoadSubjectsAsync([(node, subject)], context).ConfigureAwait(false);
        await _attributeLoader.LoadAttributesAsync(context.Variables, context).ConfigureAwait(false);

        // The rounds that the browse cache serves send no request that would observe the cancellation.
        cancellationToken.ThrowIfCancellationRequested();

        // A detached root is not an error, which would be retried for as long as it stays detached.
        if (context.IsRootAttached)
        {
            try
            {
                context.Commit();
            }
            finally
            {
                _isRepeat = context.IsRepeat;
            }
        }
        else
        {
            LogDetachedRoot();
        }

        return context.MonitoredItems;
    }

    private void LogDetachedRoot() => _logger.LogWarning(
        "The load ends without changing the model, because its root subject is detached. Start the source again once the subject is attached, because a reconnect does not load it.");

    private async Task LoadSubjectsAsync(
        IReadOnlyList<(ReferenceDescription Node, IInterceptorSubject Subject)> subjects,
        OpcUaLoadContext context)
    {
        if (subjects.Count == 0)
        {
            return;
        }

        // Phase 1: Filter valid subjects, batch-browse
        var (validSubjects, allBrowseResults) = await FilterAndBrowseSubjectsAsync(subjects, context).ConfigureAwait(false);
        if (validSubjects.Count == 0)
        {
            return;
        }

        // Phase 2: Classify children, collect dynamic nodes
        var allDynamicObjectNodes = new Dictionary<NodeId, ReferenceDescription>();
        var allDynamicVariableNodes = new Dictionary<NodeId, ReferenceDescription>();
        var subjectStates = new List<SubjectState>(validSubjects.Count);

        foreach (var (subject, registeredSubject, subjectNodeId) in validSubjects)
        {
            var distinctReferences = context.DistinctByResolvedNodeId(allBrowseResults[subjectNodeId]);

            var childEntries = await ClassifyChildReferencesAsync(
                registeredSubject, distinctReferences,
                allDynamicObjectNodes, allDynamicVariableNodes,
                context).ConfigureAwait(false);

            subjectStates.Add(new SubjectState(subject, registeredSubject, childEntries));
        }

        // Phase 3: Batch resolve types (populates the context's browse cache for reuse by Collections and next-level Subjects)
        var objectTypeMap = await ResolveObjectTypesAsync(allDynamicObjectNodes, context).ConfigureAwait(false);

        var variableTypeMap = allDynamicVariableNodes.Count > 0
            ? await _configuration.TypeResolver!.ResolveVariableNodeTypesAsync(context.Session, allDynamicVariableNodes.Values, context.CancellationToken).ConfigureAwait(false)
            : new Dictionary<NodeId, Type?>();

        // Phase 4: Dispatch properties and load children
        await LoadChildPropertiesAsync(subjectStates, objectTypeMap, variableTypeMap, context).ConfigureAwait(false);
    }

    private async Task<(
        List<(IInterceptorSubject Subject, RegisteredSubject RegisteredSubject, NodeId NodeId)> ValidSubjects,
        IReadOnlyDictionary<NodeId, IReadOnlyList<ReferenceDescription>> BrowseResults)>
        FilterAndBrowseSubjectsAsync(
            IReadOnlyList<(ReferenceDescription Node, IInterceptorSubject Subject)> subjects,
            OpcUaLoadContext context)
    {
        var browsedSubjects = new List<(IInterceptorSubject Subject, NodeId NodeId)>(subjects.Count);

        foreach (var (node, subject) in subjects)
        {
            if (subject.TryGetRegisteredSubject() is null || !context.LoadedSubjects.Add(subject))
            {
                continue;
            }

            var resolved = context.ResolveNodeId(node.NodeId);
            if (resolved is null)
            {
                _logger.LogWarning(
                    "Skipping subject '{Subject}' (NodeId: {NodeId}): the namespace URI is not registered in the session's NamespaceTable. Its properties keep their current values and are not monitored.",
                    subject.GetType().Name, node.NodeId);
                continue;
            }

            browsedSubjects.Add((subject, resolved));
        }

        var browseResults = await context.BrowseAsync(browsedSubjects.Select(entry => entry.NodeId)).ConfigureAwait(false);

        var validSubjects = new List<(IInterceptorSubject Subject, RegisteredSubject RegisteredSubject, NodeId NodeId)>(browsedSubjects.Count);
        foreach (var (subject, nodeId) in browsedSubjects)
        {
            // A NodeId absent from the result was not browsed to completion.
            if (!browseResults.ContainsKey(nodeId))
            {
                _logger.LogWarning(
                    "Skipping subject '{Subject}' (NodeId: {NodeId}): its browse did not complete. Its properties keep their current values and are not monitored.",
                    subject.GetType().Name, nodeId);
            }
            // Read after the browse, because a detach and attach meanwhile replaces the registration.
            else if (subject.TryGetRegisteredSubject() is { } registeredSubject)
            {
                validSubjects.Add((subject, registeredSubject, nodeId));
            }
        }

        return (validSubjects, browseResults);
    }

    private async Task<List<ChildEntry>>
        ClassifyChildReferencesAsync(
            RegisteredSubject registeredSubject,
            List<(ReferenceDescription Reference, NodeId NodeId)> distinctReferences,
            Dictionary<NodeId, ReferenceDescription> dynamicObjectNodes,
            Dictionary<NodeId, ReferenceDescription> dynamicVariableNodes,
            OpcUaLoadContext context)
    {
        var childEntries = new List<ChildEntry>(distinctReferences.Count);
        var entryIndices = new Dictionary<RegisteredSubjectProperty, int>(distinctReferences.Count);

        for (var i = 0; i < distinctReferences.Count; i++)
        {
            var (nodeReference, resolvedNodeId) = distinctReferences[i];

            var property = await _configuration.Mapper
                .TryGetPropertyAsync(new OpcUaLookupKey(nodeReference, context.Session, _subject), registeredSubject, context.CancellationToken)
                .ConfigureAwait(false);

            if (property is not null)
            {
                // Only one of several siblings that map to the same property is loaded. Another one would claim its
                // attributes as well, or stage a subject tree that no property holds.
                var entry = new ChildEntry(nodeReference, resolvedNodeId, property);
                if (entryIndices.TryAdd(property, childEntries.Count))
                {
                    childEntries.Add(entry);
                    continue;
                }

                var index = entryIndices[property];
                var existingEntry = childEntries[index];
                var isPreferred = context.IsPreferredNode(
                    property, resolvedNodeId, existingEntry.ResolvedNodeId,
                    nodeReference.NodeClass == NodeClass.Variable && resolvedNodeId.CompareTo(existingEntry.ResolvedNodeId) < 0);
                if (isPreferred)
                {
                    childEntries[index] = entry;
                }

                _logger.LogWarning(
                    "Skipping OPC UA child '{BrowseName}' (NodeId: {NodeId}): the sibling {LoadedNodeId} also maps to property '{Subject}.{Property}' and is loaded instead.",
                    nodeReference.BrowseName.Name, isPreferred ? existingEntry.ResolvedNodeId : resolvedNodeId,
                    isPreferred ? resolvedNodeId : existingEntry.ResolvedNodeId, property.Subject.GetType().Name, property.Name);
                continue;
            }

            if (registeredSubject.TryGetProperty(nodeReference.BrowseName.Name) is not null)
            {
                _logger.LogDebug(
                    "Skipping OPC UA child '{BrowseName}' (NodeId: {NodeId}): a property with this name is already declared on the registered subject but the mapper returned no mapping (likely a BrowseName collision with an unmapped property, or a mapping that targets a different NodeId).",
                    nodeReference.BrowseName.Name, nodeReference.NodeId);
                continue;
            }

            var addAsDynamic = _configuration.ShouldAddDynamicProperty is not null &&
                await _configuration.ShouldAddDynamicProperty(nodeReference, context.CancellationToken).ConfigureAwait(false);

            if (!addAsDynamic)
            {
                continue;
            }

            childEntries.Add(new ChildEntry(nodeReference, resolvedNodeId, null));
            if (nodeReference.NodeClass == NodeClass.Object)
            {
                dynamicObjectNodes.TryAdd(resolvedNodeId, nodeReference);
            }
            else if (nodeReference.NodeClass == NodeClass.Variable)
            {
                dynamicVariableNodes.TryAdd(resolvedNodeId, nodeReference);
            }
        }

        return childEntries;
    }

    private async Task<Dictionary<NodeId, Type>> ResolveObjectTypesAsync(Dictionary<NodeId, ReferenceDescription> objectNodes, OpcUaLoadContext context)
    {
        var objectTypeMap = new Dictionary<NodeId, Type>();
        if (objectNodes.Count == 0)
        {
            return objectTypeMap;
        }

        var objectBrowseResults = await context.BrowseAsync(objectNodes.Keys).ConfigureAwait(false);
        foreach (var (nodeId, node) in objectNodes)
        {
            // Missing entry = browse returned a bad status (BrowseNodesAsync deliberately
            // omits failed NodeIds so they aren't cached). Leave unset; TryCreateDynamicProperty
            // logs "Could not infer type" and skips.
            if (objectBrowseResults.TryGetValue(nodeId, out var children))
            {
                objectTypeMap[nodeId] = await _configuration.TypeResolver!
                    .ResolveObjectNodeTypeAsync(new OpcUaObjectNodeContext(context.Session, node, nodeId, children), context.CancellationToken)
                    .ConfigureAwait(false);
            }
        }

        return objectTypeMap;
    }

    private async Task LoadChildPropertiesAsync(
        List<SubjectState> subjectStates,
        Dictionary<NodeId, Type> objectTypeMap,
        IReadOnlyDictionary<NodeId, Type?> variableTypeMap,
        OpcUaLoadContext context)
    {
        var pendingVariableSubjects = new List<(RegisteredSubjectProperty Property, NodeId NodeId)>();
        var pendingContainers = new List<(RegisteredSubjectProperty Property, NodeId NodeId, string BrowseName)>();
        var children = new List<(ReferenceDescription Node, IInterceptorSubject Subject)>();

        foreach (var (stateSubject, stateRegisteredSubject, stateChildEntries) in subjectStates)
        {
            context.CancellationToken.ThrowIfCancellationRequested();

            for (var i = 0; i < stateChildEntries.Count; i++)
            {
                var (nodeReference, resolvedNodeId, property) = stateChildEntries[i];

                property ??= TryCreateDynamicProperty(
                    stateRegisteredSubject, nodeReference, resolvedNodeId,
                    objectTypeMap, variableTypeMap, context);

                if (property is null)
                {
                    continue;
                }

                if (!_configuration.Mapper.TryGetMapping(property, _subject, out var nodeConfiguration))
                {
                    continue;
                }

                if (property.IsSubjectReference)
                {
                    if (nodeConfiguration.NodeClass == OpcUaNodeClass.Variable)
                    {
                        pendingVariableSubjects.Add((property, resolvedNodeId));
                    }
                    else
                    {
                        var subjectToLoad = await PrepareSubjectReferenceAsync(
                            property, nodeReference, resolvedNodeId, stateSubject,
                            context).ConfigureAwait(false);

                        if (subjectToLoad is not null)
                        {
                            children.Add((nodeReference, subjectToLoad));
                        }
                    }
                }
                else if (property.IsSubjectCollection || property.IsSubjectDictionary)
                {
                    pendingContainers.Add((property, resolvedNodeId, nodeReference.BrowseName.Name));
                }
                else
                {
                    context.QueueClaim(property.Reference, resolvedNodeId);
                    context.Variables.Add((property, resolvedNodeId));
                }
            }
        }

        await LoadVariableSubjectReferencesAsync(pendingVariableSubjects, context).ConfigureAwait(false);
        await LoadCollectionsAndDictionariesAsync(pendingContainers, children, context).ConfigureAwait(false);

        // One recursion over every child of the level, whichever branch kind led to it, so the
        // level below is browsed in one call and the round-trip count grows with depth alone.
        await LoadSubjectsAsync(children, context).ConfigureAwait(false);
    }

    private RegisteredSubjectProperty? TryCreateDynamicProperty(
        RegisteredSubject registeredSubject,
        ReferenceDescription nodeReference,
        NodeId resolvedNodeId,
        Dictionary<NodeId, Type> objectTypeMap,
        IReadOnlyDictionary<NodeId, Type?> variableTypeMap,
        OpcUaLoadContext context)
    {
        Type? inferredType = null;
        if (nodeReference.NodeClass == NodeClass.Object)
        {
            objectTypeMap.TryGetValue(resolvedNodeId, out inferredType);
        }
        else if (nodeReference.NodeClass == NodeClass.Variable)
        {
            variableTypeMap.TryGetValue(resolvedNodeId, out inferredType);
        }

        if (inferredType is null)
        {
            _logger.LogWarning(
                "Could not infer type for dynamic property '{PropertyName}' (NodeId: {NodeId}). Skipping property.",
                nodeReference.BrowseName.Name, nodeReference.NodeId);
            return null;
        }

        // Siblings may share a BrowseName under different NodeIds; AddProperty would throw on the second. Checked only
        // here, so that a sibling without a known type does not take the name.
        if (registeredSubject.Subject.Properties.ContainsKey(nodeReference.BrowseName.Name))
        {
            _logger.LogWarning(
                "Skipping OPC UA child '{BrowseName}' (NodeId: {NodeId}): a sibling already added a dynamic property with this BrowseName.",
                nodeReference.BrowseName.Name, nodeReference.NodeId);
            return null;
        }

        var attributes = _configuration.TypeResolver!.GetAttributesForDynamicProperty(
            new OpcUaDynamicPropertyContext(context.Session, nodeReference, resolvedNodeId, inferredType, registeredSubject, nodeReference.BrowseName.Name));

        // Added eagerly, not staged: a property left behind by a failed load is re-matched by
        // NodeId and re-monitored on the next load.
        // The accessors share one closure with the outer lambda and live as long as the property, so
        // neither may use the node reference.
        var propertyName = nodeReference.BrowseName.Name;
        object? value = null;
        return context.TryAddProperty(registeredSubject.Subject, currentSubject => currentSubject.AddProperty(
            propertyName,
            inferredType,
            _ => value,
            (_, o) => value = o,
            attributes));
    }

    /// <returns>
    /// The subject the level below loads for this reference, or null when another path in this
    /// load already produced the node's subject and loads it, or the application changes the property.
    /// </returns>
    private async Task<IInterceptorSubject?> PrepareSubjectReferenceAsync(
        RegisteredSubjectProperty property,
        ReferenceDescription nodeReference,
        NodeId resolvedNodeId,
        IInterceptorSubject parentSubject,
        OpcUaLoadContext context)
    {
        // Read before the children, so that a write in between shows up as a changed value.
        var currentValue = property.GetValue();

        // Read from the current registration: a detach clears the children of this one for good.
        if (property.Reference.TryGetRegisteredProperty()?.Children is not { } existingChildren)
        {
            return null;
        }

        // A write stores its value before it takes the lifecycle lock to update the children. A binding queued now
        // would take the value of the application for the one to replace.
        var existingSubject = existingChildren.IsEmpty ? null : existingChildren[0].Subject;
        if (!ReferenceEquals(currentValue, existingSubject))
        {
            _logger.LogWarning(
                "Skipping OPC UA child '{BrowseName}' (NodeId: {NodeId}): the application is setting {Subject}.{Property}. Its subject is not monitored.",
                nodeReference.BrowseName.Name, nodeReference.NodeId, property.Subject.GetType().Name, property.Name);
            return null;
        }

        if (context.TryGetSharedSubject(resolvedNodeId, property.Reference) is { } reusedSubject)
        {
            context.QueueBinding(property, currentValue, reusedSubject);
            return null;
        }

        var reusableSubject = context.TryReuseSubject(existingSubject, resolvedNodeId, property.Reference);
        var subjectToLoad = reusableSubject
            ?? await _configuration.SubjectFactory.CreateSubjectAsync(property, nodeReference, context.Session, context.CancellationToken).ConfigureAwait(false);

        if (reusableSubject is null)
        {
            context.RegisterStagedSubject(subjectToLoad, parentSubject.Context);
            context.QueueBinding(property, currentValue, subjectToLoad);
        }

        context.AddSubject(resolvedNodeId, subjectToLoad);
        return subjectToLoad;
    }

    // A Variable subject's value property does not load attributes: OPC UA Variable attributes
    // are modeled as peer properties of the Variable subject, matched below.
    private async Task LoadVariableSubjectReferencesAsync(
        List<(RegisteredSubjectProperty Property, NodeId NodeId)> variableNodes,
        OpcUaLoadContext context)
    {
        if (variableNodes.Count == 0)
        {
            return;
        }

        // Dedup by childSubject: when two parent properties reference the same Variable
        // subject (graph-shaped address space, not tree), pick the smaller NodeId so the
        // outcome is reproducible across loads regardless of browse order, matching
        // OpcUaLoadContext.QueueClaim's tie-break.
        var nodeByChildSubject = new Dictionary<RegisteredSubject, NodeId>();

        foreach (var (property, nodeId) in variableNodes)
        {
            var children = property.Reference.TryGetRegisteredProperty()?.Children ?? [];
            var childSubject = (children.IsEmpty ? null : (IInterceptorSubject?)children[0].Subject)?.TryGetRegisteredSubject();
            if (childSubject is null)
            {
                _logger.LogWarning(
                    "Skipping OPC UA Variable-typed subject reference '{Subject}.{Property}' (NodeId: {NodeId}): no child subject was pre-constructed. The parent type must instantiate this property in its constructor.",
                    property.Subject.GetType().Name, property.Name, nodeId);
                continue;
            }

            if (!nodeByChildSubject.TryGetValue(childSubject, out var existing) || nodeId.CompareTo(existing) < 0)
            {
                nodeByChildSubject[childSubject] = nodeId;
            }
        }

        var browseResults = await context.BrowseAsync(nodeByChildSubject.Values).ConfigureAwait(false);

        foreach (var (childSubject, nodeId) in nodeByChildSubject)
        {
            var valueProperty = childSubject.TryGetValueProperty(_configuration.Mapper, _subject)?.Property;
            if (valueProperty is not null)
            {
                context.QueueClaim(valueProperty.Reference, nodeId);
            }

            if (!browseResults.TryGetValue(nodeId, out var rawChildren))
            {
                continue;
            }

            var childNodes = context.DistinctByResolvedNodeId(rawChildren);

            // Pre-compute name lookup once per childSubject so child-to-property matching is O(C+P), not O(C*P).
            var propertiesByName = new Dictionary<string, RegisteredSubjectProperty>(childSubject.Properties.Length);
            foreach (var childProperty in childSubject.Properties)
            {
                if (childProperty == valueProperty)
                {
                    continue;
                }
                var name = childProperty.ResolvePropertyName(_configuration.Mapper, _subject);
                if (name is null)
                {
                    continue;
                }
                if (!propertiesByName.TryAdd(name, childProperty))
                {
                    _logger.LogWarning(
                        "Variable subject '{Subject}' has multiple properties resolving to the OPC UA browse name '{BrowseName}'. Keeping '{KeptProperty}', dropping '{DroppedProperty}'. Check the Mapper for browse-name collisions.",
                        childSubject.Subject.GetType().Name, name, propertiesByName[name].Name, childProperty.Name);
                }
            }

            foreach (var (childNode, childNodeId) in childNodes)
            {
                if (propertiesByName.TryGetValue(childNode.BrowseName.Name, out var match))
                {
                    context.QueueClaim(match.Reference, childNodeId);
                }
            }
        }
    }

    private async Task LoadCollectionsAndDictionariesAsync(
        List<(RegisteredSubjectProperty Property, NodeId NodeId, string BrowseName)> pendingContainers,
        List<(ReferenceDescription Node, IInterceptorSubject Subject)> children,
        OpcUaLoadContext context)
    {
        if (pendingContainers.Count == 0)
        {
            return;
        }

        var browseResults = await context.BrowseAsync(pendingContainers.Select(container => container.NodeId)).ConfigureAwait(false);

        foreach (var (property, nodeId, browseName) in pendingContainers)
        {
            if (!browseResults.TryGetValue(nodeId, out var rawChildren))
            {
                // Missing entry = the browse failed with a permanent bad status (transient
                // failures abort the whole load). Keep the property's current items rather
                // than overwriting them with an empty container.
                _logger.LogWarning(
                    "Skipping OPC UA collection or dictionary '{Subject}.{Property}' (NodeId: {NodeId}): its browse did not complete. Its existing items are kept and not monitored.",
                    property.Subject.GetType().Name, property.Name, nodeId);
                continue;
            }

            // Read before the children, so that a write in between shows up as a changed value.
            var currentValue = property.GetValue();

            // Read from the current registration: a detach clears the children of this one for good.
            if (property.Reference.TryGetRegisteredProperty()?.Children is not { } existingChildren)
            {
                continue;
            }

            var childNodes = context.DistinctByResolvedNodeId(rawChildren);
            object container;
            List<(ReferenceDescription Node, IInterceptorSubject Subject)> containerChildren;
            if (property.IsSubjectDictionary)
            {
                var entries = new Dictionary<object, IInterceptorSubject>(childNodes.Count);
                containerChildren = await ResolveChildSubjectsAsync(property, existingChildren, childNodes, browseName, entries, context).ConfigureAwait(false);
                container = DefaultSubjectFactory.Instance.CreateSubjectDictionary(property.Type, entries);
            }
            else
            {
                containerChildren = await ResolveChildSubjectsAsync(property, existingChildren, childNodes, browseName, null, context).ConfigureAwait(false);
                container = DefaultSubjectFactory.Instance.CreateSubjectCollection(property.Type, containerChildren.Select(child => child.Subject));
            }

            context.QueueBinding(property, currentValue, container);
            children.AddRange(containerChildren);
        }
    }

    // Reuses existing children when possible: dictionaries match by converted key,
    // collections match by index position (so server-side reordering between loads
    // rebinds existing subjects to new items). A non-null dictionaryEntries marks a
    // dictionary and receives each kept child under its converted key.
    private async Task<List<(ReferenceDescription Node, IInterceptorSubject Subject)>> ResolveChildSubjectsAsync(
        RegisteredSubjectProperty property,
        ImmutableArray<SubjectPropertyChild> existingChildren,
        List<(ReferenceDescription Reference, NodeId NodeId)> childNodes,
        string containerBrowseName,
        Dictionary<object, IInterceptorSubject>? dictionaryEntries,
        OpcUaLoadContext context)
    {
        var isDictionary = dictionaryEntries is not null;
        var keyType = isDictionary ? property.Type.GetDictionaryKeyAndValueTypes().Key : null;
        var existingByKey = new Dictionary<object, IInterceptorSubject?>(isDictionary ? existingChildren.Length : 0);
        if (isDictionary)
        {
            foreach (var existing in existingChildren)
            {
                if (existing.Index is { } index)
                {
                    existingByKey[index] = existing.Subject;
                }
            }
        }

        // Two children can convert to the same dictionary key (e.g. 'Items[a]' and a bracket-less
        // sibling 'a', or 'Items[1]' and 'Items[01]' for an int key). The loser is skipped before
        // its subject is created so it is never staged, claimed, or monitored (it would be
        // committed yet unreachable from the graph); the first reference wins, matching the
        // sibling dedup in ClassifyChildReferencesAsync.
        var children = new List<(ReferenceDescription Node, IInterceptorSubject Subject)>(childNodes.Count);

        for (var i = 0; i < childNodes.Count; i++)
        {
            var (childNode, nodeId) = childNodes[i];

            IInterceptorSubject? childSubject;
            object factoryIndex;

            if (isDictionary)
            {
                if (!TryConvertDictionaryKey(childNode.BrowseName.Name, containerBrowseName, keyType!, out var key))
                {
                    _logger.LogWarning(
                        "Skipping OPC UA dictionary child '{BrowseName}' (NodeId: {NodeId}): its key does not convert to {KeyType}.",
                        childNode.BrowseName.Name, nodeId, keyType!.Name);
                    continue;
                }

                if (dictionaryEntries!.ContainsKey(key))
                {
                    _logger.LogWarning(
                        "Skipping OPC UA dictionary child '{BrowseName}' (NodeId: {NodeId}): a sibling already produced the same dictionary key.",
                        childNode.BrowseName.Name, nodeId);
                    continue;
                }

                existingByKey.TryGetValue(key, out childSubject);
                factoryIndex = key;
            }
            else
            {
                childSubject = i < existingChildren.Length ? existingChildren[i].Subject : null;
                factoryIndex = i;
            }

            childSubject = context.TryReuseSubject(childSubject, nodeId, property.Reference) ?? context.TryGetSharedSubject(nodeId, property.Reference);

            var isFreshlyCreated = childSubject is null;
            childSubject ??= await _configuration.SubjectFactory.CreateCollectionSubjectAsync(
                property, childNode, factoryIndex, context.Session, context.CancellationToken).ConfigureAwait(false);

            if (isFreshlyCreated)
            {
                context.RegisterStagedSubject(childSubject, property.Subject.Context);
            }

            context.AddSubject(nodeId, childSubject);
            children.Add((childNode, childSubject));
            dictionaryEntries?.Add(factoryIndex, childSubject);
        }

        return children;
    }

    private static bool TryConvertDictionaryKey(string browseName, string containerBrowseName, Type keyType, [NotNullWhen(true)] out object? key)
    {
        // Only a member named after its container carries its key in brackets; any other browse
        // name is the key itself, which is how a dictionary published with its raw keys reads.
        var rawKey = OpcUaBrowseName.TryGetMemberKey(browseName, containerBrowseName, out var memberKey)
            ? memberKey.ToString()
            : browseName;

        try
        {
            key = DictionaryKeyConverter.Convert(rawKey, keyType);
            return true;
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException or InvalidCastException or OverflowException)
        {
            key = null;
            return false;
        }
    }
}
