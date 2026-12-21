using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.Devices.ZWave.Tests.Testing;

/// <summary>Counts what the hub sent to a simulated stick.</summary>
internal static class SimulatorCounts
{
    /// <summary>Counts the connects: each reads the controller's home ID and own node ID once.</summary>
    public static int CountConnects(this SimulatedController simulator) =>
        simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.GetControllerId);

    /// <summary>Counts the frames for a node: commands, pings and requests for its node information.</summary>
    public static int CountFramesTo(this SimulatedController simulator, byte nodeId) =>
        simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function is FunctionId.SendData or FunctionId.RequestNodeInfo && frame.Payload[0] == nodeId);
}
