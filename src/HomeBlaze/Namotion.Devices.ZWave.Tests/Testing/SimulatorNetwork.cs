using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.Devices.ZWave.Tests.Testing;

/// <summary>Changes which nodes the controller's memory lists, as an inclusion or exclusion with another tool does.</summary>
internal static class SimulatorNetwork
{
    /// <summary>
    /// Lists the controller and the given nodes from the next connect on; each must be a node of the simulator. A node of the
    /// simulator that is not listed gets no frame.
    /// </summary>
    public static void SetNetworkNodes(this SimulatedController simulator, params byte[] nodeIds)
    {
        var nodeBitmask = new byte[29];
        foreach (var nodeId in nodeIds.Append(SimulatedController.OwnNodeId))
        {
            nodeBitmask[(nodeId - 1) / 8] |= (byte)(1 << ((nodeId - 1) % 8));
        }

        simulator.Stick.SetResponse(FunctionId.GetSerialApiInitData, [0x05, 0x08, 29, .. nodeBitmask, 0x05, 0x00]);
    }
}
