using Microsoft.Extensions.Logging;
using Opc.Ua;
using Opc.Ua.Client;

namespace Namotion.Interceptor.OpcUa.Client.Loading;

internal static class OpcUaSessionExtensions
{
    private const uint NodeClassMask = (uint)NodeClass.Variable | (uint)NodeClass.Object;

    // Soft cap when a server reports 0/null (or an int-overflowing value) for its
    // per-call operation limit. The upper clamp keeps a hostile or buggy server from
    // producing a negative batch size, which would corrupt the batching loop math.
    private const int DefaultBatchLimit = 256;

    private static int ToBatchLimit(uint? limit) => limit is > 0 and <= int.MaxValue ? (int)limit : DefaultBatchLimit;

    private static int GetMaxNodesPerBrowse(ISession session) => ToBatchLimit(session.OperationLimits?.MaxNodesPerBrowse);

    private static int GetMaxNodesPerRead(ISession session) => ToBatchLimit(session.OperationLimits?.MaxNodesPerRead);

    /// <summary>
    /// Lowers the operation limit of the session after a rejected batch, so that later batches start at the
    /// lower size. Only for a status about the number of nodes: the size of a message depends on the nodes
    /// in it, so it says nothing about other batches.
    /// </summary>
    private static void LowerMaxNodesPerBrowse(ISession session, ServiceResultException exception, int count)
    {
        if (exception.StatusCode == StatusCodes.BadTooManyOperations && session.OperationLimits is { } limits)
        {
            limits.MaxNodesPerBrowse = (uint)count;
        }
    }

    /// <inheritdoc cref="LowerMaxNodesPerBrowse"/>
    private static void LowerMaxNodesPerRead(ISession session, ServiceResultException exception, int count)
    {
        if (exception.StatusCode == StatusCodes.BadTooManyOperations && session.OperationLimits is { } limits)
        {
            limits.MaxNodesPerRead = (uint)count;
        }
    }

    /// <summary>
    /// Browses multiple nodes in batched calls, collecting all references including
    /// continuation-point pages. Deduplicates input NodeIds. A NodeId present in the result was
    /// browsed to completion (possibly to an empty reference list); one that failed this round,
    /// whether the first page returned a permanent bad status or pagination stopped part-way, is
    /// omitted rather than reported with a truncated child list.
    /// </summary>
    public static async Task<Dictionary<NodeId, ReferenceDescriptionCollection>> BrowseNodesAsync(
        this ISession session,
        IEnumerable<NodeId> nodeIds,
        uint maxReferencesPerNode,
        int maxContinuationRounds,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var uniqueNodeIds = nodeIds.Distinct().ToList();
        var result = new Dictionary<NodeId, ReferenceDescriptionCollection>(uniqueNodeIds.Count);
        await BrowseInBatchesAsync(session, uniqueNodeIds, CreateChildrenDescription, int.MaxValue, maxReferencesPerNode, maxContinuationRounds, result, logger, cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <summary>
    /// Browses the supertypes of several types in batched calls. A type that the server does not know is omitted.
    /// </summary>
    public static async Task<Dictionary<NodeId, ReferenceDescriptionCollection>> BrowseSuperTypesAsync(
        this ISession session,
        List<NodeId> typeIds,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        // A type has one supertype, so neither limit is reached by a server that follows the specification.
        var result = new Dictionary<NodeId, ReferenceDescriptionCollection>(typeIds.Count);
        await BrowseInBatchesAsync(session, typeIds, CreateSuperTypeDescription, int.MaxValue, 0, 1, result, logger, cancellationToken).ConfigureAwait(false);
        return result;
    }

    private static BrowseDescription CreateChildrenDescription(NodeId nodeId) => new()
    {
        NodeId = nodeId,
        BrowseDirection = BrowseDirection.Forward,
        ReferenceTypeId = ReferenceTypeIds.HierarchicalReferences,
        IncludeSubtypes = true,
        NodeClassMask = NodeClassMask,
        ResultMask = (uint)BrowseResultMask.All
    };

    private static BrowseDescription CreateSuperTypeDescription(NodeId nodeId) => new()
    {
        NodeId = nodeId,
        BrowseDirection = BrowseDirection.Inverse,
        ReferenceTypeId = ReferenceTypeIds.HasSubtype,
        NodeClassMask = (uint)NodeClass.DataType,
        ResultMask = (uint)BrowseResultMask.None
    };

    /// <summary>
    /// Reads multiple node attributes in batched calls with split-and-retry on
    /// <c>BadTooManyOperations</c>. Returns a positionally aligned
    /// <see cref="DataValueCollection"/> where <c>allResults[i]</c> corresponds to
    /// <paramref name="nodesToRead"/>[i]. Short server responses are padded with
    /// <c>BadUnexpectedError</c> to maintain alignment. Best-effort: bad statuses are
    /// never thrown here, so each caller decides how to handle them.
    /// </summary>
    public static async Task<DataValueCollection> ReadNodesAsync(
        this ISession session,
        ReadValueIdCollection nodesToRead,
        TimestampsToReturn timestampsToReturn,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var allResults = new DataValueCollection(nodesToRead.Count);
        if (nodesToRead.Count == 0)
        {
            return allResults;
        }

        await ReadInBatchesAsync(session, nodesToRead, int.MaxValue, timestampsToReturn, allResults, logger, cancellationToken).ConfigureAwait(false);
        return allResults;
    }

    /// <summary>
    /// Deduplicates browse references by resolving each <see cref="ExpandedNodeId"/>
    /// to a canonical <see cref="NodeId"/> via the session's namespace table.
    /// References with unresolvable namespace URIs, missing BrowseName, or a duplicate
    /// resolved NodeId are skipped (each skip is logged) so downstream consumers can
    /// safely access <c>Reference.BrowseName.Name</c>. Because skips shorten the result,
    /// consumers that align it positionally (e.g. collection child reuse) can shift.
    /// </summary>
    public static List<(ReferenceDescription Reference, NodeId NodeId)> DistinctByResolvedNodeId(
        this ISession session,
        IReadOnlyCollection<ReferenceDescription> references,
        ILogger logger)
    {
        var seen = new HashSet<NodeId>(references.Count);
        var result = new List<(ReferenceDescription, NodeId)>(references.Count);
        foreach (var reference in references)
        {
            if (string.IsNullOrEmpty(reference.BrowseName?.Name))
            {
                logger.LogWarning(
                    "Skipping browse reference with missing BrowseName (NodeId '{NodeId}').",
                    reference.NodeId);
                continue;
            }
            var nodeId = ExpandedNodeId.ToNodeId(reference.NodeId, session.NamespaceUris);
            if (nodeId is null)
            {
                logger.LogWarning(
                    "Skipping browse reference '{BrowseName}' with unresolvable NodeId '{NodeId}': namespace URI is not registered in the session's NamespaceTable.",
                    reference.BrowseName.Name, reference.NodeId);
                continue;
            }
            if (!seen.Add(nodeId))
            {
                // Debug, not Warning: a node reachable through more than one hierarchical
                // reference is normal in OPC UA address spaces, so this is expected traffic.
                logger.LogDebug(
                    "Skipping duplicate browse reference '{BrowseName}' resolving to already-seen NodeId '{NodeId}'.",
                    reference.BrowseName.Name, nodeId);
                continue;
            }
            result.Add((reference, nodeId));
        }
        return result;
    }

    private static async Task BrowseInBatchesAsync(
        ISession session,
        List<NodeId> nodeIds,
        Func<NodeId, BrowseDescription> createDescription,
        int maxBatchSize,
        uint maxReferencesPerNode,
        int maxContinuationRounds,
        Dictionary<NodeId, ReferenceDescriptionCollection> result,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < nodeIds.Count)
        {
            // Read for every batch, because a rejected batch lowers the limit.
            var count = Math.Min(nodeIds.Count - offset, Math.Min(maxBatchSize, GetMaxNodesPerBrowse(session)));
            var batch = nodeIds.GetRange(offset, count);

            BrowseResponse response;
            try
            {
                response = await session.BrowseAsync(
                    null, null,
                    maxReferencesPerNode,
                    new BrowseDescriptionCollection(batch.Select(createDescription)),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (ServiceResultException ex) when (count > 1 && OpcUaStatusCodeClassifier.IsBatchTooLarge(ex))
            {
                logger.LogWarning(
                    "BrowseAsync rejected batch of {Count} nodes ({StatusCode}). Splitting into smaller batches.",
                    count, ex.StatusCode);

                LowerMaxNodesPerBrowse(session, ex, count / 2);
                await BrowseInBatchesAsync(session, batch, createDescription, count / 2, maxReferencesPerNode, maxContinuationRounds, result, logger, cancellationToken).ConfigureAwait(false);
                offset += count;
                continue;
            }

            // A server can cap the results without reporting a limit, so the nodes without one go into the next
            // batch. A response without any result aborts the load below.
            count = Math.Clamp(response.Results.Count, 1, count);

            // A server without a free continuation point refuses one with BadNoContinuationPoints, or evicts its
            // oldest ones, which fails their BrowseNext with BadContinuationPointInvalid. Those nodes are browsed
            // again in batches of at most half this one, so the retry converges; a single node is never collected
            // here, so its status aborts the load as transient instead.
            var retryNodeIds = count > 1 ? new List<NodeId>() : null;
            await CollectReferencesAsync(session, batch, response.Results, count, maxContinuationRounds, result, retryNodeIds, logger, cancellationToken).ConfigureAwait(false);

            if (retryNodeIds is { Count: > 0 })
            {
                logger.LogWarning(
                    "The server had no continuation points left for {RetryCount} of {Count} nodes. Browsing them again in smaller batches.",
                    retryNodeIds.Count, count);

                await BrowseInBatchesAsync(session, retryNodeIds, createDescription, count / 2, maxReferencesPerNode, maxContinuationRounds, result, logger, cancellationToken).ConfigureAwait(false);
            }

            offset += count;
        }
    }

    /// <summary>
    /// Merges the response of one batch and follows its continuation points until every node is complete. No point is
    /// left open on the server, also when it throws.
    /// </summary>
    private static async Task CollectReferencesAsync(
        ISession session,
        List<NodeId> nodeIds,
        BrowseResultCollection results,
        int count,
        int maxContinuationRounds,
        Dictionary<NodeId, ReferenceDescriptionCollection> result,
        List<NodeId>? retryNodeIds,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var current = new List<(NodeId NodeId, byte[] ContinuationPoint)>();
        var next = new List<(NodeId NodeId, byte[] ContinuationPoint)>();
        try
        {
            await MergeBrowseResultsAsync(session, "Browse", results, count, i => nodeIds[i], result, current, retryNodeIds, logger).ConfigureAwait(false);

            // One round drains every pending continuation point, possibly in several calls, so the cap
            // bounds the pages of a node and not the number of calls.
            for (var round = 1; current.Count > 0; round++)
            {
                if (round > maxContinuationRounds)
                {
                    logger.LogWarning(
                        "Aborting BrowseNext after {MaxRounds} rounds with {Remaining} continuation points still pending. Their nodes are left out; raise MaxBrowseContinuationRounds if the server needs more rounds for them.",
                        maxContinuationRounds, current.Count);

                    // What was collected is a prefix of their children, and a NodeId in the result is a complete one.
                    foreach (var (nodeId, _) in current)
                    {
                        result.Remove(nodeId);
                    }
                    break;
                }

                await BrowseNextInBatchesAsync(session, current, int.MaxValue, result, next, retryNodeIds, logger, cancellationToken).ConfigureAwait(false);

                (current, next) = (next, current);
                next.Clear();
            }
        }
        finally
        {
            await ReleaseContinuationPointsAsync(session, current, logger).ConfigureAwait(false);
            await ReleaseContinuationPointsAsync(session, next, logger).ConfigureAwait(false);
        }
    }

    private static async Task ReleaseContinuationPointsAsync(
        ISession session,
        List<(NodeId NodeId, byte[] ContinuationPoint)> continuationPoints,
        ILogger logger)
    {
        if (continuationPoints.Count == 0)
        {
            return;
        }

        var batchSize = GetMaxNodesPerBrowse(session);
        for (var offset = 0; offset < continuationPoints.Count; offset += batchSize)
        {
            try
            {
                // Per batch, not shared: one shared budget would let a slow first batch consume
                // the whole timeout and cancel every remaining release without ever calling.
                using var releaseTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                var end = Math.Min(offset + batchSize, continuationPoints.Count);
                var collection = new ByteStringCollection(end - offset);
                for (var i = offset; i < end; i++)
                {
                    collection.Add(continuationPoints[i].ContinuationPoint);
                }
                await session.BrowseNextAsync(null, true, collection, releaseTimeout.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Best-effort release of continuation points failed at offset {Offset}.", offset);
            }
        }
    }

    /// <summary>
    /// Routes continuation points from a browse or browse-next response: good in-range results go to
    /// <paramref name="goodPoints"/> (the caller releases these if it later aborts), while bad-status
    /// results and any extras the server returned beyond <paramref name="count"/> are released
    /// immediately so unfollowed pages do not leak server-side.
    /// </summary>
    private static async Task CollectContinuationPointsAsync(
        ISession session,
        BrowseResultCollection results,
        int count,
        Func<int, NodeId> nodeIdAt,
        List<(NodeId NodeId, byte[] ContinuationPoint)> goodPoints,
        ILogger logger)
    {
        List<(NodeId NodeId, byte[] ContinuationPoint)>? orphanedPoints = null;
        for (var i = 0; i < results.Count; i++)
        {
            if (results[i].ContinuationPoint is { Length: > 0 } continuationPoint)
            {
                if (i < count && StatusCode.IsGood(results[i].StatusCode))
                {
                    goodPoints.Add((nodeIdAt(i), continuationPoint));
                }
                else
                {
                    (orphanedPoints ??= []).Add((i < count ? nodeIdAt(i) : NodeId.Null, continuationPoint));
                }
            }
        }

        if (orphanedPoints is { Count: > 0 })
        {
            await ReleaseContinuationPointsAsync(session, orphanedPoints, logger).ConfigureAwait(false);
        }
    }

    private static async Task BrowseNextInBatchesAsync(
        ISession session,
        List<(NodeId NodeId, byte[] ContinuationPoint)> current,
        int maxBatchSize,
        Dictionary<NodeId, ReferenceDescriptionCollection> result,
        List<(NodeId NodeId, byte[] ContinuationPoint)> next,
        List<NodeId>? retryNodeIds,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < current.Count)
        {
            var count = Math.Min(current.Count - offset, Math.Min(maxBatchSize, GetMaxNodesPerBrowse(session)));
            var batch = current.GetRange(offset, count);
            offset += count;

            BrowseNextResponse nextResponse;
            try
            {
                nextResponse = await session.BrowseNextAsync(
                    null, false, new ByteStringCollection(batch.Select(entry => entry.ContinuationPoint)), cancellationToken).ConfigureAwait(false);
            }
            catch (ServiceResultException ex) when (count > 1 && OpcUaStatusCodeClassifier.IsBatchTooLarge(ex))
            {
                logger.LogWarning(
                    "BrowseNextAsync rejected batch of {Count} continuation points ({StatusCode}). Splitting into smaller batches.",
                    count, ex.StatusCode);

                LowerMaxNodesPerBrowse(session, ex, count / 2);
                await BrowseNextInBatchesAsync(session, batch, count / 2, result, next, retryNodeIds, logger, cancellationToken).ConfigureAwait(false);
                continue;
            }

            // Fresh continuation points go to `next`, which the caller releases on abort together with
            // the point still pending in `current` for a slot whose result is missing.
            await MergeBrowseResultsAsync(session, "BrowseNext", nextResponse.Results, count, i => batch[i].NodeId, result, next, retryNodeIds, logger).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Merges one Browse or BrowseNext response into <paramref name="result"/>: good references are
    /// appended to their node's bucket, a permanent bad status omits the node, and a transient bad
    /// status or a missing result slot throws <see cref="OpcUaTransientServiceException"/>. The
    /// continuation points of good in-range results are collected into
    /// <paramref name="continuationPoints"/> before any result is merged, so the caller can release
    /// them when the merge throws; those of bad-status and extra results are released here. When
    /// <paramref name="retryNodeIds"/> is non-null, a node whose continuation point the server no
    /// longer knows is omitted and collected there for the caller to browse again, instead of thrown.
    /// </summary>
    private static async Task MergeBrowseResultsAsync(
        ISession session,
        string operation,
        BrowseResultCollection results,
        int count,
        Func<int, NodeId> nodeIdAt,
        Dictionary<NodeId, ReferenceDescriptionCollection> result,
        List<(NodeId NodeId, byte[] ContinuationPoint)> continuationPoints,
        List<NodeId>? retryNodeIds,
        ILogger logger)
    {
        var actual = results.Count;
        if (actual != count)
        {
            logger.LogWarning(
                "{Operation} returned {Actual} results but {Expected} were requested.",
                operation, actual, count);
        }

        await CollectContinuationPointsAsync(session, results, count, nodeIdAt, continuationPoints, logger).ConfigureAwait(false);

        for (var i = 0; i < count; i++)
        {
            var nodeId = nodeIdAt(i);
            if (i >= actual)
            {
                // Abort so the load retries instead of loading the node with a truncated child list.
                throw new OpcUaTransientServiceException(operation, nodeId, (StatusCode)StatusCodes.BadUnexpectedError);
            }

            var browseResult = results[i];
            if (!StatusCode.IsGood(browseResult.StatusCode))
            {
                // Drops the pages collected so far, which would leave the child list truncated.
                result.Remove(nodeId);
                if (retryNodeIds is not null && browseResult.StatusCode.Code is StatusCodes.BadNoContinuationPoints or StatusCodes.BadContinuationPointInvalid)
                {
                    retryNodeIds.Add(nodeId);
                    continue;
                }

                OpcUaStatusCodeClassifier.ThrowIfLoadMustRetry(browseResult.StatusCode, operation, nodeId);
                logger.LogWarning(
                    "{Operation} returned permanent bad status for {NodeId} ({StatusCode}); omitting the node from this load.",
                    operation, nodeId, browseResult.StatusCode);
                continue;
            }

            if (!result.TryGetValue(nodeId, out var bucket))
            {
                result[nodeId] = bucket = [];
            }
            bucket.AddRange(browseResult.References ?? []);
        }
    }

    private static async Task ReadInBatchesAsync(
        ISession session,
        ReadValueIdCollection nodesToRead,
        int maxBatchSize,
        TimestampsToReturn timestampsToReturn,
        DataValueCollection allResults,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < nodesToRead.Count)
        {
            var count = Math.Min(nodesToRead.Count - offset, Math.Min(maxBatchSize, GetMaxNodesPerRead(session)));
            var batch = count == nodesToRead.Count ? nodesToRead : new ReadValueIdCollection(nodesToRead.GetRange(offset, count));
            offset += count;

            ReadResponse response;
            try
            {
                response = await session.ReadAsync(null, 0, timestampsToReturn, batch, cancellationToken).ConfigureAwait(false);
            }
            catch (ServiceResultException ex) when (count > 1 && OpcUaStatusCodeClassifier.IsBatchTooLarge(ex))
            {
                logger.LogWarning(
                    "ReadAsync rejected batch of {Count} items ({StatusCode}). Splitting into smaller batches.",
                    count, ex.StatusCode);

                LowerMaxNodesPerRead(session, ex, count / 2);
                await ReadInBatchesAsync(session, batch, count / 2, timestampsToReturn, allResults, logger, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (response.Results.Count != count)
            {
                logger.LogWarning(
                    "ReadAsync returned {Actual} results but {Expected} were requested. Padding to preserve positional alignment.",
                    response.Results.Count, count);
            }

            for (var i = 0; i < count; i++)
            {
                allResults.Add(i < response.Results.Count
                    ? response.Results[i]
                    : new DataValue { StatusCode = StatusCodes.BadUnexpectedError });
            }
        }
    }
}
