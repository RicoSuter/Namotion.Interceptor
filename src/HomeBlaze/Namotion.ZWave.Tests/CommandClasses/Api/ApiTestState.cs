using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Network;

namespace Namotion.ZWave.Tests.CommandClasses.Api;

/// <summary>Sets endpoint state on the dispatch loop, as the interview will.</summary>
internal static class ApiTestState
{
    public static Task SetVersionAsync(ZWaveController controller, ZWaveEndpoint endpoint, ZWaveCommandClassId commandClass, byte version) =>
        controller.Network.InvokeAsync(() =>
            {
                var commandClasses = endpoint.State.CommandClasses.ToDictionary();
                commandClasses[commandClass] = new CommandClassState(version, IsSupported: true, IsControlled: false, IsInterviewed: false);
                endpoint.State = EndpointState.Create(commandClasses) with { CapabilityReports = endpoint.State.CapabilityReports };
            })
            .WaitAsync(TestTimeouts.Default);

    public static Task SetCapabilityReportsAsync(ZWaveController controller, ZWaveEndpoint endpoint, params IZWaveCommand[] reports) =>
        controller.Network.InvokeAsync(() => endpoint.State = endpoint.State with { CapabilityReports = [.. reports] })
            .WaitAsync(TestTimeouts.Default);
}
