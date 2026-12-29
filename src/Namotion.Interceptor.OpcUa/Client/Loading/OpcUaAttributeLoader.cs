using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Registry.Abstractions;
using Opc.Ua;

namespace Namotion.Interceptor.OpcUa.Client.Loading;

/// <summary>
/// Loads OPC UA attribute nodes (both attributes declared on the C# model and dynamic attributes
/// discovered at runtime) for a batch of variable nodes. Drives the multi-round traversal that
/// walks attributes of attributes until no new nodes appear or the configured limit is reached.
/// </summary>
internal sealed class OpcUaAttributeLoader
{
    private readonly IInterceptorSubject _subject;
    private readonly OpcUaClientConfiguration _configuration;
    private readonly ILogger _logger;

    public OpcUaAttributeLoader(
        IInterceptorSubject subject,
        OpcUaClientConfiguration configuration,
        ILogger logger)
    {
        _subject = subject;
        _configuration = configuration;
        _logger = logger;
    }

    /// <summary>
    /// One node of the traversal: the property it maps to and the variable property whose
    /// chain of attributes led to it.
    /// </summary>
    private readonly record struct TraversalEntry(
        RegisteredSubjectProperty Property,
        NodeId NodeId,
        RegisteredSubjectProperty RootProperty);

    /// <summary>
    /// Candidate dynamic attribute discovered in a round, deferred until the batch
    /// type-resolution step at the end of the round.
    /// </summary>
    private readonly record struct DynamicAttributeNode(
        RegisteredSubjectProperty OwnerProperty,
        RegisteredSubjectProperty RootProperty,
        NodeId ChildNodeId,
        ReferenceDescription ChildNode,
        string BrowseName);

    /// <summary>
    /// Runs the multi-round attribute traversal over <paramref name="variableNodes"/>: each round
    /// browses the current variable nodes, matches known attributes and (when configured) adds
    /// dynamic attributes, then feeds those attributes back as the next round so attributes-of-
    /// attributes are discovered until no new nodes appear or <see cref="OpcUaClientConfiguration.MaxAttributeTraversalDepth"/>
    /// is reached.
    /// </summary>
    public async Task LoadAttributesAsync(
        IReadOnlyList<(RegisteredSubjectProperty Property, NodeId NodeId)> variableNodes,
        OpcUaLoadContext context)
    {
        if (variableNodes.Count == 0)
        {
            return;
        }

        // Processing the same (property, parent node) pair twice would re-claim its
        // already-monitored sub-attributes.
        var processedEntries = new HashSet<(RegisteredSubjectProperty Property, NodeId ParentNodeId)>();

        // Tracks the NodeIds already traversed under each variable property. A dynamic attribute
        // pointing back at one of them would rebuild the chain from that node without end, so it
        // is skipped; MaxAttributeTraversalDepth stays as the backstop.
        var visitedNodeIds = new HashSet<(RegisteredSubjectProperty RootProperty, NodeId NodeId)>();

        var currentRound = new List<TraversalEntry>(variableNodes.Count);
        foreach (var (property, nodeId) in variableNodes)
        {
            currentRound.Add(new TraversalEntry(property, nodeId, property));
        }

        var traversal = 0;
        while (currentRound.Count > 0)
        {
            // A round served entirely from the browse cache awaits no I/O, so check here to stay
            // responsive to cancellation between rounds.
            context.CancellationToken.ThrowIfCancellationRequested();

            if (++traversal > _configuration.MaxAttributeTraversalDepth)
            {
                _logger.LogWarning(
                    "Aborting attribute traversal after {MaxTraversals} levels with {Remaining} entries still pending, which are left out. Raise MaxAttributeTraversalDepth unless the address space has a cycle.",
                    _configuration.MaxAttributeTraversalDepth, currentRound.Count);
                break;
            }

            currentRound = await ProcessAttributeRoundAsync(currentRound, processedEntries, visitedNodeIds, context).ConfigureAwait(false);
        }
    }

    private async Task<List<TraversalEntry>> ProcessAttributeRoundAsync(
        List<TraversalEntry> currentRound,
        HashSet<(RegisteredSubjectProperty Property, NodeId ParentNodeId)> processedEntries,
        HashSet<(RegisteredSubjectProperty RootProperty, NodeId NodeId)> visitedNodeIds,
        OpcUaLoadContext context)
    {
        var parentIds = new HashSet<NodeId>(currentRound.Count);
        foreach (var entry in currentRound)
        {
            parentIds.Add(entry.NodeId);
        }

        var browseResults = await context.BrowseAsync(parentIds).ConfigureAwait(false);

        // Memoize per parent so two entries sharing a parent (alias case) don't recompute.
        var distinctChildren = new Dictionary<NodeId, List<(ReferenceDescription Reference, NodeId NodeId)>>(browseResults.Count);
        foreach (var (parentNodeId, rawChildren) in browseResults)
        {
            distinctChildren[parentNodeId] = context.DistinctByResolvedNodeId(rawChildren);
        }

        var dynamicAttributeNodes = new List<DynamicAttributeNode>();
        var nextRound = new List<TraversalEntry>();

        foreach (var entry in currentRound)
        {
            if (!processedEntries.Add((entry.Property, entry.NodeId)))
            {
                continue;
            }

            visitedNodeIds.Add((entry.RootProperty, entry.NodeId));

            if (!distinctChildren.TryGetValue(entry.NodeId, out var childNodes) || childNodes.Count == 0)
            {
                continue;
            }

            var processedBrowseNames = MatchKnownAttributes(entry, childNodes, nextRound, context);
            await CollectDynamicAttributesAsync(entry, childNodes, processedBrowseNames, visitedNodeIds, dynamicAttributeNodes, context).ConfigureAwait(false);
        }

        await CreateDynamicAttributesAsync(dynamicAttributeNodes, nextRound, context).ConfigureAwait(false);
        return nextRound;
    }

    private HashSet<string> MatchKnownAttributes(
        TraversalEntry entry,
        List<(ReferenceDescription Reference, NodeId NodeId)> childNodes,
        List<TraversalEntry> nextRound,
        OpcUaLoadContext context)
    {
        // childNodes have non-null BrowseName.Name (filtered at the session boundary in DistinctByResolvedNodeId).
        var childByBrowseName = new Dictionary<string, NodeId>(childNodes.Count);
        foreach (var (childNode, childNodeId) in childNodes)
        {
            childByBrowseName.TryAdd(childNode.BrowseName.Name, childNodeId);
        }

        var processedBrowseNames = new HashSet<string>();
        foreach (var attribute in entry.Property.Attributes)
        {
            if (!_configuration.Mapper.TryGetMapping(attribute, _subject, out var attributeConfiguration))
            {
                continue;
            }

            var attributeBrowseName = attributeConfiguration.BrowseName ?? attribute.BrowseName;
            if (!childByBrowseName.TryGetValue(attributeBrowseName, out var matchingNodeId))
            {
                continue;
            }

            processedBrowseNames.Add(attributeBrowseName);
            context.QueueClaim(attribute.Reference, matchingNodeId);
            nextRound.Add(new TraversalEntry(attribute, matchingNodeId, entry.RootProperty));
        }
        return processedBrowseNames;
    }

    private async Task CollectDynamicAttributesAsync(
        TraversalEntry entry,
        List<(ReferenceDescription Reference, NodeId NodeId)> childNodes,
        HashSet<string> processedBrowseNames,
        HashSet<(RegisteredSubjectProperty RootProperty, NodeId NodeId)> visitedNodeIds,
        List<DynamicAttributeNode> dynamicAttributeNodes,
        OpcUaLoadContext context)
    {
        var (property, parentNodeId, rootProperty) = entry;
        foreach (var (childNode, childNodeId) in childNodes)
        {
            if (childNode.NodeClass != NodeClass.Variable)
            {
                continue;
            }

            var browseName = childNode.BrowseName.Name;
            if (!processedBrowseNames.Add(browseName))
            {
                continue;
            }

            if (visitedNodeIds.Contains((rootProperty, childNodeId)))
            {
                _logger.LogDebug(
                    "Skipping OPC UA child '{AttributeName}' on '{PropertyName}' (parent {ParentNodeId}, child {ChildNodeId}): the child node was already traversed under '{RootPropertyName}', so the attribute chain cycles.",
                    browseName, property.Name, parentNodeId, childNodeId, rootProperty.Name);
                continue;
            }

            if (property.TryGetAttribute(browseName) is not null)
            {
                _logger.LogWarning(
                    "Skipping OPC UA child '{AttributeName}' on '{PropertyName}' (parent {ParentNodeId}, child {ChildNodeId}): an attribute with this name is already declared on the property (a C# attribute without an OPC UA mapping, or registered by a lifecycle handler).",
                    browseName, property.Name, parentNodeId, childNode.NodeId);
                continue;
            }

            var addAsDynamic = _configuration.ShouldAddDynamicAttribute is not null &&
                await _configuration.ShouldAddDynamicAttribute(childNode, context.CancellationToken).ConfigureAwait(false);
            if (!addAsDynamic)
            {
                continue;
            }

            dynamicAttributeNodes.Add(new DynamicAttributeNode(property, rootProperty, childNodeId, childNode, browseName));
        }
    }

    private async Task CreateDynamicAttributesAsync(
        List<DynamicAttributeNode> dynamicAttributeNodes,
        List<TraversalEntry> nextRound,
        OpcUaLoadContext context)
    {
        if (dynamicAttributeNodes.Count == 0)
        {
            return;
        }

        var variableReferences = new List<ReferenceDescription>(dynamicAttributeNodes.Count);
        foreach (var entry in dynamicAttributeNodes)
        {
            variableReferences.Add(entry.ChildNode);
        }
        var resolvedTypes = await _configuration.TypeResolver!.ResolveVariableNodeTypesAsync(context.Session, variableReferences, context.CancellationToken).ConfigureAwait(false);

        foreach (var entry in dynamicAttributeNodes)
        {
            resolvedTypes.TryGetValue(entry.ChildNodeId, out var inferredType);
            if (inferredType is null)
            {
                _logger.LogWarning(
                    "Could not infer type for dynamic attribute '{AttributeName}' on property '{PropertyName}' (NodeId: {NodeId}). Skipping attribute.",
                    entry.BrowseName, entry.OwnerProperty.Name, entry.ChildNode.NodeId);
                continue;
            }

            // Sibling parents sharing a BrowseName resolve to the same owner property, so two
            // entries of one round can stage the same attribute; AddAttribute would throw.
            if (entry.OwnerProperty.TryGetAttribute(entry.BrowseName) is not null)
            {
                _logger.LogWarning(
                    "Skipping dynamic attribute '{AttributeName}' on property '{PropertyName}' (NodeId: {NodeId}): an attribute with this name was already created by a sibling entry in this round.",
                    entry.BrowseName, entry.OwnerProperty.Name, entry.ChildNode.NodeId);
                continue;
            }

            var attributes = _configuration.TypeResolver!.GetAttributesForDynamicAttribute(
                new OpcUaDynamicAttributeContext(
                    context.Session, entry.ChildNode, entry.ChildNodeId, inferredType, entry.OwnerProperty, entry.BrowseName));

            // Like TryCreateDynamicProperty: added eagerly, so a leftover from a failed load
            // survives, but MatchKnownAttributes re-matches it on the next load (via its
            // attached OpcUaNodeAttribute mapping) and re-monitors it.
            // As there, the lambdas may not use the entry, which holds the node reference.
            var ownerName = entry.OwnerProperty.Name;
            var attributeName = entry.BrowseName;
            object? value = null;
            var dynamicAttribute = context.TryAddProperty(entry.OwnerProperty.Subject, currentSubject =>
                currentSubject.TryGetProperty(ownerName)?.AddAttribute(
                    attributeName,
                    inferredType,
                    _ => value,
                    (_, o) => value = o,
                    attributes));

            if (dynamicAttribute is null)
            {
                continue;
            }

            context.QueueClaim(dynamicAttribute.Reference, entry.ChildNodeId);
            nextRound.Add(new TraversalEntry(dynamicAttribute, entry.ChildNodeId, entry.RootProperty));
        }
    }
}
