using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Network;

/// <summary>
/// The command class stage of a node's interview: Manufacturer Specific, the command class versions and the Multi Channel
/// endpoints. A step whose result is known is skipped, so a later attempt resumes where the last one stopped. Every result
/// is applied on the dispatch loop.
/// </summary>
internal sealed class CommandClassInterview(ZWaveNetwork network, ZWaveNode node)
{
    private readonly ILogger _logger = network.Logger;

    /// <summary>
    /// Runs the steps that are not complete. A transmission failure and a missing report the interview cannot continue
    /// without (Manufacturer Specific, Multi Channel End Point and Capability Reports) throw; any other missing report has
    /// a fallback.
    /// </summary>
    /// <exception cref="ZWaveTimeoutException">A critical report did not arrive, or the controller did not answer in time.</exception>
    /// <exception cref="ZWaveTransmitException">The node did not acknowledge a Get.</exception>
    /// <exception cref="ZWaveControllerException">The controller rejected a request.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var root = node.Endpoints[0];
        await InterviewManufacturerSpecificAsync(root, cancellationToken).ConfigureAwait(false);
        await InterviewVersionsAsync(root, cancellationToken).ConfigureAwait(false);
        await InterviewMultiChannelAsync(root, cancellationToken).ConfigureAwait(false);
    }

    private async Task InterviewManufacturerSpecificAsync(ZWaveEndpoint root, CancellationToken cancellationToken)
    {
        if (!NeedsInterview(root, ZWaveCommandClassId.ManufacturerSpecific))
        {
            return;
        }

        var report = await root.GetAsync<ManufacturerSpecificReport>(new ManufacturerSpecificGet(), cancellationToken: cancellationToken).ConfigureAwait(false);
        await ApplyAsync(root, state => state.WithCapabilityReports(ZWaveCommandClassId.ManufacturerSpecific, [report])).ConfigureAwait(false);
    }

    // As zwave-js: the version of Version first, then Version Get, then Basic, which no node information lists, and the
    // other command classes this library has a definition for, in ascending order.
    private async Task InterviewVersionsAsync(ZWaveEndpoint root, CancellationToken cancellationToken)
    {
        var state = root.State;
        if (!state.Supported.ContainsKey(ZWaveCommandClassId.Version))
        {
            if (state.CommandClasses.Values.Any(commandClass => commandClass.Version == 0))
            {
                await ApplyAsync(root, current => current.WithUnknownVersionsAsOne()).ConfigureAwait(false);
            }

            return;
        }

        if (!NeedsInterview(root, ZWaveCommandClassId.Version))
        {
            return;
        }

        await QueryVersionAsync(root, root, ZWaveCommandClassId.Version, cancellationToken).ConfigureAwait(false);
        var versionReport = await GetOrNullAsync<VersionReport>(root, new VersionGet(), null, cancellationToken).ConfigureAwait(false);
        if (versionReport is null)
        {
            _logger.TryLog(node.Warnings.TakeLevel(), null, "Node {NodeId} did not answer Version Get; its firmware version is unknown.", node.Id);
        }

        var commandClasses = root.State.CommandClasses.Keys
            .Where(id => id is not ZWaveCommandClassId.Version and not ZWaveCommandClassId.Basic)
            .Order()
            .Prepend(ZWaveCommandClassId.Basic)
            .Where(id => ZWaveCommandClasses.GetLatestVersion(id) > 0)
            .ToArray();
        foreach (var commandClass in commandClasses)
        {
            await QueryVersionAsync(root, root, commandClass, cancellationToken).ConfigureAwait(false);
        }

        ImmutableArray<IZWaveCommand> reports = versionReport is null ? [] : [versionReport];
        await ApplyAsync(root, current => current.WithCapabilityReports(ZWaveCommandClassId.Version, reports)).ConfigureAwait(false);
    }

    // The root answers for every endpoint (SDS13782), so the Get always goes to the root. A missing report means version 1
    // for a listed command class and adds none.
    private async Task QueryVersionAsync(ZWaveEndpoint root, ZWaveEndpoint endpoint, ZWaveCommandClassId commandClass, CancellationToken cancellationToken)
    {
        var report = await GetOrNullAsync<VersionCommandClassReport>(
            root,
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
        await ApplyAsync(endpoint, state => state.WithCommandClassVersion(commandClass, version)).ConfigureAwait(false);
    }

    private async Task InterviewMultiChannelAsync(ZWaveEndpoint root, CancellationToken cancellationToken)
    {
        if (!NeedsInterview(root, ZWaveCommandClassId.MultiChannel))
        {
            return;
        }

        var discovered = await MultiChannelDiscovery.DiscoverAsync(root, cancellationToken).ConfigureAwait(false);
        await network.InvokeAsync(() => SetEndpoints(discovered)).ConfigureAwait(false);
        await InterviewEndpointVersionsAsync(root, cancellationToken).ConfigureAwait(false);
        await ApplyAsync(root, state => state.WithInterviewed(ZWaveCommandClassId.MultiChannel)).ConfigureAwait(false);
    }

    // On the dispatch loop. The endpoint objects of known indexes are kept, so subscriptions on them stay valid.
    private void SetEndpoints(IReadOnlyList<DiscoveredEndpoint> discovered)
    {
        var state = node.State;
        var endpoints = ImmutableArray.CreateBuilder<ZWaveEndpoint>(discovered.Count + 1);
        endpoints.Add(state.Endpoints[0]);
        foreach (var endpoint in discovered)
        {
            var existing = state.Endpoints.FirstOrDefault(candidate => candidate.Index == endpoint.Index) ?? new ZWaveEndpoint(node, endpoint.Index);
            existing.State = existing.State.WithCommandClasses(endpoint.CommandClasses) with
            {
                GenericDeviceClass = endpoint.GenericDeviceClass,
                SpecificDeviceClass = endpoint.SpecificDeviceClass
            };
            endpoints.Add(existing);
        }

        node.State = state with { Endpoints = endpoints.MoveToImmutable() };
    }

    // A command class the root has a version for takes the root's version; the others are asked from the root, or are
    // version 1 when the root has no Version.
    private async Task InterviewEndpointVersionsAsync(ZWaveEndpoint root, CancellationToken cancellationToken)
    {
        var rootState = root.State;
        var hasVersion = rootState.Supported.ContainsKey(ZWaveCommandClassId.Version);
        foreach (var endpoint in node.Endpoints.Skip(1))
        {
            var queried = new List<ZWaveCommandClassId>();
            await ApplyAsync(endpoint, state => TakeRootVersions(state, rootState, hasVersion, queried)).ConfigureAwait(false);
            queried.Sort();
            foreach (var commandClass in queried)
            {
                await QueryVersionAsync(root, endpoint, commandClass, cancellationToken).ConfigureAwait(false);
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

    private Task ApplyAsync(ZWaveEndpoint endpoint, Func<EndpointState, EndpointState> update) =>
        network.InvokeAsync(() => endpoint.State = update(endpoint.State));

    private async Task<TReport?> GetOrNullAsync<TReport>(ZWaveEndpoint endpoint, IZWaveCommand request, Func<TReport, bool>? predicate, CancellationToken cancellationToken)
        where TReport : class, IZWaveCommand<TReport> =>
        (TReport?)await node.SendQueue.GetAsync(endpoint, request, predicate, returnsNullOnTimeout: true, cancellationToken).ConfigureAwait(false);

    private static bool NeedsInterview(ZWaveEndpoint endpoint, ZWaveCommandClassId commandClass) =>
        endpoint.State.CommandClasses.TryGetValue(commandClass, out var state) && state.IsSupported && !state.IsInterviewed;
}
