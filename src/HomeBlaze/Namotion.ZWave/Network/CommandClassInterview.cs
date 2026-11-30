using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Network;

/// <summary>
/// The command class stage of a node's interview: Manufacturer Specific, the command class versions and the Multi Channel
/// endpoints. A step whose result is known is skipped, so a later attempt resumes where the last one stopped. Every result
/// is applied on the dispatch loop. In the <paramref name="isLastAttempt"/>, a missing Manufacturer Specific Report no
/// longer fails the attempt.
/// </summary>
internal sealed class CommandClassInterview(ZWaveNetwork network, ZWaveNode node, bool isLastAttempt)
{
    private readonly ILogger _logger = network.Logger;

    // Kept when the Multi Channel endpoints are set.
    private readonly ZWaveEndpoint _root = node.Endpoints[0];

    /// <summary>
    /// Runs the steps that are not complete. A transmission failure and a missing report the interview cannot continue
    /// without (Multi Channel End Point and Capability Reports, and Manufacturer Specific except in the last attempt) throw;
    /// any other missing report has a fallback.
    /// </summary>
    /// <exception cref="ZWaveTimeoutException">A critical report did not arrive, or the controller did not answer in time.</exception>
    /// <exception cref="ZWaveTransmitException">The node did not acknowledge a Get.</exception>
    /// <exception cref="ZWaveControllerException">The controller rejected a request.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await InterviewManufacturerSpecificAsync(cancellationToken).ConfigureAwait(false);
        await InterviewVersionsAsync(cancellationToken).ConfigureAwait(false);
        await InterviewMultiChannelAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task InterviewManufacturerSpecificAsync(CancellationToken cancellationToken)
    {
        if (!NeedsInterview(_root, ZWaveCommandClassId.ManufacturerSpecific))
        {
            return;
        }

        // Retried with the attempts, as the identity selects the device description; as in zwave-js, the interview then
        // continues without it.
        var report = await _root.GetOrNullAsync<ManufacturerSpecificReport>(new ManufacturerSpecificGet(), null, cancellationToken).ConfigureAwait(false);
        if (report is null && !isLastAttempt)
        {
            throw new ZWaveTimeoutException($"Node {node.Id} did not answer Manufacturer Specific Get.");
        }

        if (report is null)
        {
            _logger.TryLog(LogLevel.Warning, null, "Node {NodeId} did not answer Manufacturer Specific Get in the last attempt; its identity is unknown.", node.Id);
        }

        ImmutableArray<IZWaveCommand> reports = report is null ? [] : [report];
        await network.UpdateEndpointAsync(_root, state => state.WithCapabilityReports(ZWaveCommandClassId.ManufacturerSpecific, reports)).ConfigureAwait(false);
    }

    // As zwave-js: the version of Version first, then Version Get, then Basic, which no node information lists, and the
    // other command classes this library has a definition for, in ascending order.
    private async Task InterviewVersionsAsync(CancellationToken cancellationToken)
    {
        var state = _root.State;
        if (!state.Supported.ContainsKey(ZWaveCommandClassId.Version))
        {
            if (state.CommandClasses.Values.Any(commandClass => commandClass.Version == 0))
            {
                await network.UpdateEndpointAsync(_root, current => current.WithUnknownVersionsAsOne()).ConfigureAwait(false);
            }

            return;
        }

        if (!NeedsInterview(_root, ZWaveCommandClassId.Version))
        {
            return;
        }

        await QueryVersionAsync(_root, ZWaveCommandClassId.Version, cancellationToken).ConfigureAwait(false);
        var versionReport = await _root.GetOrNullAsync<VersionReport>(new VersionGet(), null, cancellationToken).ConfigureAwait(false);
        if (versionReport is null)
        {
            _logger.TryLog(node.Warnings.TakeLevel(), null, "Node {NodeId} did not answer Version Get; its firmware version is unknown.", node.Id);
        }

        var commandClasses = _root.State.CommandClasses.Keys
            .Where(id => id is not ZWaveCommandClassId.Version and not ZWaveCommandClassId.Basic)
            .Order()
            .Prepend(ZWaveCommandClassId.Basic)
            .Where(id => ZWaveCommandClasses.GetLatestVersion(id) > 0)
            .ToArray();
        foreach (var commandClass in commandClasses)
        {
            await QueryVersionAsync(_root, commandClass, cancellationToken).ConfigureAwait(false);
        }

        ImmutableArray<IZWaveCommand> reports = versionReport is null ? [] : [versionReport];
        await network.UpdateEndpointAsync(_root, current => current.WithCapabilityReports(ZWaveCommandClassId.Version, reports)).ConfigureAwait(false);
    }

    // The root answers for every endpoint (SDS13782), so the Get always goes to the root. A missing report means version 1
    // for a listed command class and adds none.
    private async Task QueryVersionAsync(ZWaveEndpoint endpoint, ZWaveCommandClassId commandClass, CancellationToken cancellationToken)
    {
        var report = await _root.GetOrNullAsync<VersionCommandClassReport>(
            new VersionCommandClassGet { RequestedCommandClass = commandClass },
            candidate => candidate.RequestedCommandClass == commandClass,
            cancellationToken).ConfigureAwait(false);
        if (report is null)
        {
            if (!endpoint.State.CommandClasses.ContainsKey(commandClass))
            {
                return;
            }

            _logger.TryLog(node.Warnings.TakeLevel(), null, "Node {NodeId} did not report the version of {CommandClass} of endpoint {Endpoint}; version 1 is assumed.", node.Id, commandClass, endpoint.Index);
        }

        var version = report?.CommandClassVersion ?? 1;
        await network.UpdateEndpointAsync(endpoint, state => state.WithCommandClassVersion(commandClass, version)).ConfigureAwait(false);
    }

    private async Task InterviewMultiChannelAsync(CancellationToken cancellationToken)
    {
        if (!NeedsInterview(_root, ZWaveCommandClassId.MultiChannel))
        {
            return;
        }

        var discovered = await MultiChannelDiscovery.DiscoverAsync(_root, cancellationToken).ConfigureAwait(false);
        await network.InvokeAsync(() => SetEndpoints(discovered)).ConfigureAwait(false);
        await InterviewEndpointVersionsAsync(cancellationToken).ConfigureAwait(false);
        await network.UpdateEndpointAsync(_root, state => state.WithInterviewed(ZWaveCommandClassId.MultiChannel)).ConfigureAwait(false);
    }

    // On the dispatch loop. The endpoint objects of known indexes are kept, also those set aside, so subscriptions on them
    // stay valid. The ones not found are set aside emptied until Complete, as a later attempt or a reinterview may find
    // them again.
    private void SetEndpoints(IReadOnlyList<DiscoveredEndpoint> discovered)
    {
        var state = node.State;
        var known = state.Endpoints.Skip(1).Concat(state.RetiredEndpoints).ToList();
        var endpoints = ImmutableArray.CreateBuilder<ZWaveEndpoint>(discovered.Count + 1);
        endpoints.Add(state.Endpoints[0]);
        foreach (var endpoint in discovered)
        {
            var existing = known.FirstOrDefault(candidate => candidate.Index == endpoint.Index) ?? new ZWaveEndpoint(node, endpoint.Index);
            existing.State = existing.State.WithCommandClasses(endpoint.CommandClasses) with
            {
                GenericDeviceClass = endpoint.GenericDeviceClass,
                SpecificDeviceClass = endpoint.SpecificDeviceClass
            };
            known.Remove(existing);
            endpoints.Add(existing);
        }

        // Emptied only once they are not listed, see CommandEncoding.GetAvailableState.
        node.State = state with { Endpoints = endpoints.MoveToImmutable(), RetiredEndpoints = [.. known] };
        foreach (var endpoint in known)
        {
            endpoint.State = EndpointState.SetAside;
        }

        network.RequestNodeCacheSave();
    }

    // A command class the root has a version for takes the root's version; the others are asked from the root, or are
    // version 1 when the root has no Version.
    private async Task InterviewEndpointVersionsAsync(CancellationToken cancellationToken)
    {
        var rootState = _root.State;
        var hasVersion = rootState.Supported.ContainsKey(ZWaveCommandClassId.Version);
        foreach (var endpoint in node.Endpoints.Skip(1))
        {
            var queried = new List<ZWaveCommandClassId>();
            await network.UpdateEndpointAsync(endpoint, state => TakeRootVersions(state, rootState, hasVersion, queried)).ConfigureAwait(false);
            queried.Sort();
            foreach (var commandClass in queried)
            {
                await QueryVersionAsync(endpoint, commandClass, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    // On the dispatch loop. Adds the command classes to ask the root about to queried.
    private static EndpointState TakeRootVersions(EndpointState state, EndpointState rootState, bool hasVersion, List<ZWaveCommandClassId> queried)
    {
        var updated = state;
        foreach (var id in state.CommandClasses.Keys)
        {
            if (rootState.CommandClasses.TryGetValue(id, out var rootCommandClass) && rootCommandClass.Version > 0)
            {
                updated = updated.WithCommandClassVersion(id, rootCommandClass.Version);
            }
            else if (hasVersion && ZWaveCommandClasses.GetLatestVersion(id) > 0)
            {
                queried.Add(id);
            }
        }

        return hasVersion ? updated : updated.WithUnknownVersionsAsOne();
    }

    private static bool NeedsInterview(ZWaveEndpoint endpoint, ZWaveCommandClassId commandClass) =>
        endpoint.State.CommandClasses.TryGetValue(commandClass, out var state) && state.IsSupported && !state.IsInterviewed;
}
