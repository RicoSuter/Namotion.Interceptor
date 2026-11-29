using System.Collections.Immutable;

namespace Namotion.ZWave.Network;

/// <summary>Discards a node's interview facts, so that its interview starts again from the start.</summary>
internal static class InterviewReset
{
    /// <summary>
    /// On the dispatch loop: lowers the node's stage to <see cref="ZWaveInterviewStage.ProtocolInfo"/>, discards its
    /// command classes, capability reports, device description and the reading of its current values, and keeps only the
    /// root endpoint. The Multi Channel endpoints are kept aside, so that the interview gives an index found again its
    /// former endpoint object. The node cache keeps the node's previous entry until the new interview is complete. The
    /// protocol info, with the device classes of the node information frame, is kept until the node sends that frame again.
    /// </summary>
    public static void Apply(ZWaveNode node)
    {
        var state = node.State;

        // Captured before the endpoints are emptied; a reinterview that replaces one not complete yet keeps the first entry.
        var cacheEntry = state.HeldCacheEntry ?? NodeSnapshots.CaptureNode(node.Id, state);
        ImmutableArray<ZWaveEndpoint> retired = [.. state.Endpoints[1..], .. state.RetiredEndpoints];
        state.Endpoints[0].State = EndpointState.Empty;
        foreach (var endpoint in retired)
        {
            endpoint.State = EndpointState.Empty;
        }

        node.State = state with
        {
            Endpoints = [state.Endpoints[0]],
            RetiredEndpoints = retired,
            InterviewStage = ZWaveInterviewStage.ProtocolInfo,
            DeviceDescription = null,
            IsDynamicRefreshDone = false,
            HeldCacheEntry = cacheEntry
        };
    }
}
