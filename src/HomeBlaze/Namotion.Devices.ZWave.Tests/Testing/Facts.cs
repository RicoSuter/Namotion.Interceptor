using Namotion.Devices.ZWave.Mapping;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave.Tests.Testing;

/// <summary>Builds node facts for the planner, routing and device tests.</summary>
internal static class Facts
{
    public static ZWaveEndpointFacts Endpoint(byte index, byte genericDeviceClass, byte specificDeviceClass, params (ZWaveCommandClassId CommandClass, byte Version)[] commandClasses) =>
        new(index, genericDeviceClass, specificDeviceClass, commandClasses.ToDictionary(entry => entry.CommandClass, entry => entry.Version), []);

    public static ZWaveEndpointFacts WithReports(this ZWaveEndpointFacts endpoint, params IZWaveCommand[] reports) =>
        endpoint with { CapabilityReports = [.. endpoint.CapabilityReports, .. reports] };

    public static ZWaveNodeFacts Node(params ZWaveEndpointFacts[] endpoints) => new([.. endpoints]);
}
