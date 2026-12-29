using Namotion.Interceptor.Testing;
using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Tests.Testing.Simulation;

/// <summary>Helpers for tests that add and remove nodes on the simulated controller.</summary>
internal static class SimulatedOperations
{
    private const byte StopMode = 0xC5;

    /// <summary>Options that allow adding and removing.</summary>
    public static readonly ZWaveControllerOptions Enabled = new() { StopNetworkManagementOnConnect = true };

    /// <summary>Waits until the operation is at a step, so that the callbacks sent before it were handled.</summary>
    public static Task WaitForStepAsync(this ZWaveNetworkOperation operation, ZWaveNetworkOperationStep step) =>
        AsyncTestHelpers.WaitUntilAsync(() => operation.Step == step, () => $"The step is {operation.Step}, not {step}");

    /// <summary>
    /// Returns the callback IDs of the STOPs the host sent for the function since its last connect, whose own STOPs come
    /// before it reads the node list, in their order, also of repetitions.
    /// </summary>
    public static byte[] GetStops(this SimulatedController simulator, byte function)
    {
        var frames = simulator.Stick.ReceivedDataFrames.ToList();
        var connect = frames.FindLastIndex(frame => frame.Function == FunctionId.GetControllerId);
        return GetStops(frames.Skip(frames.FindIndex(connect, frame => frame.Function == FunctionId.GetSerialApiInitData)), function);
    }

    /// <summary>Returns the callback IDs of every STOP the host sent for the function, also the ones of its connects.</summary>
    public static byte[] GetAllStops(this SimulatedController simulator, byte function) => GetStops(simulator.Stick.ReceivedDataFrames, function);

    /// <summary>Counts the starts the host sent for the function, also repetitions.</summary>
    public static int CountStarts(this SimulatedController simulator, byte function) =>
        simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == function && frame.Payload[0] != StopMode);

    /// <summary>Waits until the simulated controller got the given number of STOPs with a callback ID.</summary>
    public static Task WaitForStopAsync(this SimulatedController simulator, byte function, int count = 1) =>
        AsyncTestHelpers.WaitUntilAsync(() => simulator.GetStops(function).Count(callbackId => callbackId != 0) == count);

    /// <summary>Waits until a timer of the limit was started, and advances the time past it.</summary>
    public static async Task PassAsync(this SimulatedController simulator, TimeSpan limit, int occurrence = 1)
    {
        await simulator.Time.WaitForTimerAsync(limit, occurrence);
        simulator.Time.Advance(limit);
    }

    /// <summary>Adds a device as the controller does after its start: it finds it, assigns the node ID and lists the node.</summary>
    public static void FinishAdd(this SimulatedController simulator, byte nodeId, bool isController = false)
    {
        simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
        simulator.Management.SendNodeId(nodeId, isController);
        simulator.AddNetworkNode(nodeId);
        simulator.Management.SendProgress(SimulatedNetworkManagement.ProtocolDone);
    }

    /// <summary>
    /// Makes the controller execute the first write of the start without its ACK and reject the repetitions. Returns what
    /// advances the time past the wait for the lost ACK.
    /// </summary>
    public static Func<Task> LoseAckOfStart(this SimulatedController simulator, byte function)
    {
        // Earlier requests may have started a timer with the same time, so the timers are counted while the start is
        // written, before the host starts its own one.
        var acknowledgementTimeout = Enabled.AcknowledgementTimeout;
        var writes = 0;
        var timers = 0;
        simulator.Stick.AcknowledgementHandler = request =>
        {
            if (request.Function != function || request.Payload[0] == StopMode)
            {
                return null;
            }

            if (writes++ > 0)
            {
                return FakeAcknowledgement.Nak;
            }

            Volatile.Write(ref timers, simulator.Time.Timers.Count(timer => timer.DueTime == acknowledgementTimeout));
            return FakeAcknowledgement.Lost;
        };
        return async () =>
        {
            await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountStarts(function) == 1);
            await simulator.PassAsync(acknowledgementTimeout, Volatile.Read(ref timers) + 1);
        };
    }

    /// <summary>Makes the controller reject every STOP without a callback ID, so that the last STOP is never confirmed.</summary>
    public static void RejectFinalStops(this SimulatedController simulator) =>
        simulator.Stick.AcknowledgementHandler = static request => IsFinalStop(request) ? FakeAcknowledgement.Nak : null;

    /// <summary>Advances the time through the delays between the three writes of a rejected request, the given number of times.</summary>
    public static async Task PassRetransmissionsAsync(this SimulatedController simulator, int requests = 1)
    {
        for (var request = 1; request <= requests; request++)
        {
            await simulator.PassAsync(TimeSpan.FromMilliseconds(100), request);
            await simulator.PassAsync(TimeSpan.FromMilliseconds(1100), request);
        }
    }

    private static byte[] GetStops(IEnumerable<DataFrame> frames, byte function) =>
        [.. frames.Where(frame => frame.Function == function && frame.Payload[0] == StopMode).Select(frame => frame.Payload[1])];

    private static bool IsFinalStop(DataFrame request) =>
        request.Function is FunctionId.AddNodeToNetwork or FunctionId.RemoveNodeFromNetwork && request.Payload is [StopMode, 0];
}
