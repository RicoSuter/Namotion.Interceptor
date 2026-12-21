using Namotion.ZWave;

namespace Namotion.Devices.ZWave;

/// <summary>
/// One operation of a hub, from its reservation, which comes before the start in the SDK, until its result has been
/// handled. The properties that can be set are guarded by the hub's attempt lock.
/// </summary>
internal sealed class ZWaveHubOperation(ZWaveHubOperationKind kind, ZWaveController controller)
{
    public ZWaveHubOperationKind Kind { get; } = kind;

    /// <summary>Gets the controller the operation uses, also when the hub has another one meanwhile.</summary>
    public ZWaveController Controller { get; } = controller;

    /// <summary>Completes once the stick is ready or accepted the removal, or with the failure of the start.</summary>
    public TaskCompletionSource<ZWaveNetworkOperation> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TaskCompletionSource DeviceFound { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Completes once the operation ended and its result was handled; never faults.</summary>
    public TaskCompletionSource Handled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Gets or sets what cancels the start, or null before and after it.</summary>
    public CancellationTokenSource? StartCancellation { get; set; }

    public bool IsStopRequested { get; set; }

    /// <summary>Gets or sets the operation in the SDK, or null before it exists.</summary>
    public ZWaveNetworkOperation? Network { get; set; }

    /// <summary>Gets or sets the save after the saved data of the assigned ID was deleted, or null without one.</summary>
    public Task<bool>? DeletionSave { get; set; }
}
