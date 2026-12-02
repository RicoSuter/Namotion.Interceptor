using Microsoft.Extensions.Logging;
using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Network;

/// <summary>A callback of the running operation: its status and payload, and whether it has the ID of the current STOP.</summary>
internal sealed record OperationCallback(byte Status, bool HasStopId, byte[] Payload) : NetworkOperationInput
{
    /// <summary>Whether the controller found a device and reports how far it is with it.</summary>
    public bool IsDeviceProgress => Status == NetworkManagementStatus.NodeFound || IsNodeReport;

    /// <summary>Whether it names the device's node ID.</summary>
    public bool IsNodeReport => Status is NetworkManagementStatus.EndNode or NetworkManagementStatus.Controller;
}

/// <summary>
/// Picks the callbacks of one operation out of those of its function: the ones with the ID of its start or of one of its
/// STOPs, without the identical repeats and without the answers to its earlier STOPs. Which ID a controller puts on the
/// progress of a device after a STOP is not known, so either is accepted for it. Used only by the operation's loop.
/// </summary>
internal sealed class NetworkOperationCallbacks(byte function, byte startCallbackId, ILogger logger)
{
    private readonly List<byte> _stopCallbackIds = [];
    private readonly List<byte[]> _handled = [];

    // 0 without a current STOP, whose answer is or was awaited.
    private byte _currentStopCallbackId;

    /// <summary>Whether there is a current STOP, also once it was answered.</summary>
    public bool HasStop => _currentStopCallbackId != 0;

    /// <summary>Returns the callback ID of a new STOP, whose answer is awaited from now on.</summary>
    public byte BeginStop()
    {
        _currentStopCallbackId = NetworkOperationCallbackIds.Next();
        _stopCallbackIds.Add(_currentStopCallbackId);
        return _currentStopCallbackId;
    }

    /// <summary>Ignores the answer to the current STOP from now on, so that there is none.</summary>
    public void EndStop() => _currentStopCallbackId = 0;

    /// <summary>Returns the callback, or null for a frame to ignore, which is logged at Debug.</summary>
    public OperationCallback? Accept(DataFrame frame)
    {
        if (frame.Function == function
            && frame.Payload is [var callbackId, var status, ..] payload
            && IsOwnCallbackId(callbackId, status)
            && !_handled.Exists(handled => handled.AsSpan().SequenceEqual(payload)))
        {
            _handled.Add(payload);
            return new OperationCallback(status, callbackId == _currentStopCallbackId, payload);
        }

        logger.TryLog(LogLevel.Debug, null, "Ignored a callback of function 0x{Function:X2}: it repeats an earlier one, answers an earlier STOP or belongs to another operation.", frame.Function);
        return null;
    }

    /// <summary>Whether the status answers a STOP; while removing, some controllers use a reserved one.</summary>
    public bool IsStopAnswer(byte status) =>
        status is NetworkManagementStatus.Done or NetworkManagementStatus.Failed
        || (status == NetworkManagementStatus.ProtocolDone && function == FunctionId.RemoveNodeFromNetwork);

    // The ID of an earlier STOP counts only for the progress of a device.
    private bool IsOwnCallbackId(byte callbackId, byte status) =>
        callbackId == startCallbackId
        || (_stopCallbackIds.Contains(callbackId) && (callbackId == _currentStopCallbackId || !IsStopAnswer(status)));
}
