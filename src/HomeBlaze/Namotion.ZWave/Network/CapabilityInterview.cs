using System.Collections.Immutable;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Network;

/// <summary>
/// The static parts of a node's command classes: per endpoint, each supported command class not interviewed yet reads
/// its supported reports, which become the endpoint's capability reports. A command class without a static part, or in a
/// version without one, is marked interviewed at once, and a missing report is left out, so a later attempt resumes at
/// the first command class not interviewed. Every result is applied on the dispatch loop.
/// </summary>
internal sealed class CapabilityInterview(ZWaveNetwork network, ZWaveNode node)
{
    /// <summary>Interviews the static parts that are not complete; Wake Up first, then in ascending order.</summary>
    /// <exception cref="ZWaveTimeoutException">The controller did not answer in time.</exception>
    /// <exception cref="ZWaveTransmitException">The node did not acknowledge a command.</exception>
    /// <exception cref="ZWaveControllerException">The controller rejected a request.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        foreach (var endpoint in node.Endpoints)
        {
            var pending = endpoint.State.CommandClasses
                .Where(entry => entry.Value is { IsSupported: true, IsInterviewed: false })
                .Select(entry => entry.Key)
                .OrderBy(id => id != ZWaveCommandClassId.WakeUp)
                .ThenBy(id => id)
                .ToArray();
            foreach (var commandClass in pending)
            {
                var reports = await InterviewAsync(endpoint, commandClass, cancellationToken).ConfigureAwait(false);
                await network.UpdateEndpointAsync(endpoint, state => state.WithCapabilityReports(commandClass, reports)).ConfigureAwait(false);
            }
        }
    }

    // Wake Up and the lifeline belong to the root only.
    private Task<ImmutableArray<IZWaveCommand>> InterviewAsync(ZWaveEndpoint endpoint, ZWaveCommandClassId commandClass, CancellationToken cancellationToken)
    {
        if (endpoint.Index == 0 && commandClass == ZWaveCommandClassId.WakeUp)
        {
            return WakeUpInterview.RunAsync(network, endpoint, cancellationToken);
        }

        if (endpoint.Index == 0 && commandClass is ZWaveCommandClassId.Association or ZWaveCommandClassId.MultiChannelAssociation)
        {
            return LifelineInterview.RunAsync(network, endpoint, commandClass, cancellationToken);
        }

        return SupportedReportsInterview.RunAsync(endpoint, commandClass, cancellationToken);
    }
}
