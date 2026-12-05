using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Tests.Testing.Simulation;

/// <summary>
/// Keeps the host's line busy: holds back the callback of one command, which is therefore in flight until the test releases
/// it. Create it before the host connects.
/// </summary>
internal sealed class BusyLine
{
    private static readonly byte[] Ping = [(byte)ZWaveCommandClassId.NoOperation];

    private readonly SimulatedController _simulator;
    private readonly TaskCompletionSource<byte> _callbackId = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile Action? _beforeResponse;
    private byte _functionBefore;
    private int _nodeId;

    public BusyLine(SimulatedController simulator)
    {
        _simulator = simulator;
        var handler = simulator.Stick.RequestHandler!;
        simulator.Stick.RequestHandler = request => Handle(request) ?? handler(request);
    }

    /// <summary>Sends a command to a node and returns once it is in flight; the task completes after <see cref="Release"/>.</summary>
    public Task Block(ZWaveController controller, byte nodeId)
    {
        var command = SendAsync(controller, nodeId);
        _callbackId.Task.Wait(TestTimeouts.Default);
        return command;
    }

    /// <summary>
    /// Like <see cref="Block"/>, but the command follows the next request of the function, before every request that its
    /// response leads to. The task completes with the command once it is in flight.
    /// </summary>
    public async Task<Task> BlockAfter(byte function, ZWaveController controller, byte nodeId)
    {
        Task? command = null;
        _functionBefore = function;
        _beforeResponse = () => command = SendAsync(controller, nodeId);
        await _callbackId.Task;
        return command!;
    }

    /// <summary>Sends the callback of the command.</summary>
    public void Release() => _simulator.Stick.SendFrame(FrameType.Request, FunctionId.SendData, _callbackId.Task.Result, 0x00);

    private Task SendAsync(ZWaveController controller, byte nodeId)
    {
        Volatile.Write(ref _nodeId, nodeId);
        return controller.Network.Driver.SendDataAsync(nodeId, Ping, 0x25, immediate: true, CancellationToken.None);
    }

    // Under the stick's lock.
    private List<byte[]>? Handle(DataFrame request)
    {
        if (request.Function == _functionBefore && _beforeResponse is { } beforeResponse)
        {
            _beforeResponse = null;
            beforeResponse();
        }

        if (request.Function != FunctionId.SendData || request.Payload[0] != Volatile.Read(ref _nodeId))
        {
            return null;
        }

        Volatile.Write(ref _nodeId, 0);
        _callbackId.SetResult(request.Payload[^1]);
        return [FrameEncoder.Encode(FrameType.Response, FunctionId.SendData, [0x01])];
    }
}
