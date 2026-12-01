using Microsoft.Extensions.Logging;
using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Network;

/// <summary>
/// Adding or removing a node, which wait for a device in a window: the start, the window, the STOP before a device is found
/// and the cleanup. A derived class follows the device that was found and decides the outcome. Every exit after the start
/// request may have been written ends with the cleanup: the final STOP and, while the connection works, the node list. One
/// loop takes the inputs one at a time, so the steps need no lock.
/// </summary>
internal abstract class WindowOperation : ZWaveNetworkOperation
{
    private const int FinalStopAttempts = 3;

    private readonly byte _function;
    private readonly TimeSpan _initialWindow;
    private readonly TimeSpan _reportLimit;
    private readonly byte _startCallbackId = NetworkOperationCallbackIds.Next();
    private readonly NetworkOperationCallbacks _callbacks;

    // Used only by the loop: whether the controller finished with the device that was found, or answered the STOP before one
    // was found.
    private bool _isFinished;
    private bool _isStopAnswered;

    private volatile bool _isStopConfirmed;

    protected WindowOperation(NetworkManagement management, ZWaveNetworkOperationKind kind, byte function, TimeSpan window, TimeSpan reportLimit)
        : base(management, kind)
    {
        ThrowIfInvalidWindow(window);
        _function = function;
        _initialWindow = window;
        _reportLimit = reportLimit;
        _callbacks = new NetworkOperationCallbacks(function, _startCallbackId, Network.Logger);
    }

    /// <inheritdoc />
    internal override byte? SettleStart() => StartClaim.TryCancel() || _isStopConfirmed ? null : _function;

    /// <summary>
    /// Follows the device from the callback that names its node ID. Returns whether the callbacks say that the controller
    /// finished with it; otherwise, the cleanup must end it.
    /// </summary>
    protected abstract Task<bool> FollowDeviceAsync(OperationCallback report);

    /// <summary>Decides the outcome after the cleanup when the controller finished with the device.</summary>
    protected abstract Task<ZWaveNetworkOperationOutcome> DecideAsync(IReadOnlySet<byte> nodeIds);

    /// <inheritdoc />
    private protected override void OnStartCanceled() => Inputs.Post(new StartCanceledInput());

    /// <inheritdoc />
    private protected override async Task<ZWaveNetworkOperationResult> ExecuteAsync()
    {
        try
        {
            if (await FindDeviceAsync().ConfigureAwait(false) is { } callback)
            {
                // Answers to the STOP that crossed the device never count as having finished with it.
                _callbacks.EndStop();
                TryUpdate(static status => status with { Step = ZWaveNetworkOperationStep.DeviceFound, Window = null, IsDeviceFound = true });
                var report = callback.IsNodeReport ? callback : await ReadCallbackAsync(_reportLimit).ConfigureAwait(false);
                _isFinished = report is { IsNodeReport: true } && await FollowDeviceAsync(report).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (!Aborted.IsCancellationRequested && !Network.IsStoppedException(exception))
        {
            // Also an error ends with the cleanup.
            Network.Logger.TryLog(LogLevel.Error, exception, "The operation {Kind} failed unexpectedly.", Kind);
            FailStart("The operation failed unexpectedly.", exception);
        }

        // A start that was canceled before it was written needs no cleanup.
        return StartClaim.TryCancel()
            ? CreateResult(ZWaveNetworkOperationOutcome.NoDevice, isStopConfirmed: true)
            : await CleanUpAsync().ConfigureAwait(false);
    }

    /// <summary>Returns the next callback of the operation, or null once the limit passed.</summary>
    protected async Task<OperationCallback?> ReadCallbackAsync(TimeSpan limit)
    {
        var deadline = StartDeadline(limit);
        while (await ReadAsync(deadline).ConfigureAwait(false) is { } input)
        {
            if (input is OperationCallback callback)
            {
                return callback;
            }
        }

        return null;
    }

    /// <summary>
    /// Sends a STOP with its own callback ID and returns the callback that ends the wait for its answer: the answer, the
    /// progress of a device or an unexpected one. Returns null when the STOP failed or no answer came in time. A DONE with
    /// the ID of the start is no answer, and LEARN_READY can cross a STOP.
    /// </summary>
    protected async Task<OperationCallback?> StopAndWaitAsync()
    {
        var claim = new RequestClaim();
        _ = SendAsync(claim, NetworkManagementFrames.Stop(_callbacks.BeginStop()));
        var answer = await WaitForStopAnswerAsync(claim).ConfigureAwait(false);

        // A STOP that is still queued must not interrupt a device that was found meanwhile.
        claim.TryCancel();
        return answer;
    }

    private async Task<OperationCallback?> WaitForStopAnswerAsync(RequestClaim claim)
    {
        var deadline = StartDeadline(NetworkOperationLimits.Cleanup);
        while (await ReadAsync(deadline).ConfigureAwait(false) is { } input)
        {
            switch (input)
            {
                case RequestCompletedInput completed when completed.Claim == claim:
                    if (completed.Failure is not null)
                    {
                        return null;
                    }

                    deadline = StartDeadline(NetworkOperationLimits.StopAnswer);
                    break;

                case OperationCallback callback when callback.HasStopId || callback.Status is not (NetworkManagementStatus.LearnReady or NetworkManagementStatus.Done):
                    return callback;
            }
        }

        return null;
    }

    // Returns the first callback of the device that was found, or null when none was found.
    private async Task<OperationCallback?> FindDeviceAsync()
    {
        if (!await WaitUntilReadyAsync().ConfigureAwait(false))
        {
            return null;
        }

        // Nothing closes the window when it was restarted as it ended.
        while (!TryUpdate(CloseWindowUnlessOpen))
        {
            if (await ReadAsync(Status.Window).ConfigureAwait(false) is OperationCallback callback)
            {
                return callback.Status == NetworkManagementStatus.NodeFound ? callback : null;
            }
        }

        // A device found before the answer is followed to its end.
        var answer = await StopAndWaitAsync().ConfigureAwait(false);
        if (answer is { IsDeviceProgress: true })
        {
            return answer;
        }

        _isStopAnswered = answer is { HasStopId: true } && _callbacks.IsStopAnswer(answer.Status);
        return null;
    }

    // Returns whether the window is open, or a canceled start may have been written, whose window is closed at once. A
    // LEARN_READY handled before the ACK of the start counts, as it proves that the controller got the start.
    private async Task<bool> WaitUntilReadyAsync()
    {
        _ = SendAsync(StartClaim, NetworkManagementFrames.Start(_startCallbackId));
        OperationDeadline? deadline = null;
        while (await ReadAsync(deadline).ConfigureAwait(false) is { } input)
        {
            switch (input)
            {
                case StartCanceledInput:
                    FailStart("The start was canceled, and the controller is being stopped.", new OperationCanceledException("The start was canceled."));
                    return StartClaim.IsTaken;

                case RequestCompletedInput { Failure: { } failure } when StartClaim.IsTaken:
                    FailStart("The controller did not accept the start, and it is being stopped.", failure);
                    return false;

                case RequestCompletedInput { Failure: null }:
                    deadline = StartDeadline(NetworkOperationLimits.Ready);
                    break;

                case OperationCallback { Status: NetworkManagementStatus.LearnReady }:
                    TryUpdate(status => status with { Step = ZWaveNetworkOperationStep.WaitingForDevice, Window = StartDeadline(_initialWindow) });
                    CompleteStart();
                    return true;

                case OperationCallback { Status: var status }:
                    FailStart("The controller could not start, and it is being stopped.", new ZWaveControllerException($"The controller reported status {status} instead of being ready."));
                    return false;
            }
        }

        FailStart("The controller did not become ready, and it is being stopped.", new ZWaveTimeoutException($"The controller did not become ready within {NetworkOperationLimits.Ready.TotalSeconds} s."));
        return false;
    }

    private NetworkOperationStatus? CloseWindowUnlessOpen(NetworkOperationStatus status) =>
        status.Window is { } window && window.GetRemaining(Network.Options.TimeProvider) > TimeSpan.Zero ? null : CloseWindow(status);

    private async Task<ZWaveNetworkOperationResult> CleanUpAsync()
    {
        TryUpdate(static status => status with { Step = ZWaveNetworkOperationStep.CleaningUp, Window = null });
        await SendFinalStopAsync().ConfigureAwait(false);
        var nodeIds = await TryReadNodeIdsAsync().ConfigureAwait(false);

        // Runs after every callback that came before the node list.
        await Network.InvokeAsync(static () => { }).ConfigureAwait(false);
        _isStopAnswered &= !HasLateProgress();
        var outcome = nodeIds is null ? ZWaveNetworkOperationOutcome.Unclear : await DecideAnyAsync(nodeIds).ConfigureAwait(false);
        return CreateResult(outcome, _isStopConfirmed);
    }

    private async Task<ZWaveNetworkOperationOutcome> DecideAnyAsync(IReadOnlySet<byte> nodeIds)
    {
        if (_isFinished)
        {
            return await DecideAsync(nodeIds).ConfigureAwait(false);
        }

        // Without the answer, the controller may still handle a device.
        return _isStopAnswered && IsUnchanged(nodeIds) ? ZWaveNetworkOperationOutcome.NoDevice : ZWaveNetworkOperationOutcome.Unclear;
    }

    private bool HasLateProgress()
    {
        var hasProgress = false;
        while (Inputs.TryRead(out var input))
        {
            hasProgress |= input is FrameInput { Frame: var frame } && _callbacks.Accept(frame) is { IsDeviceProgress: true };
        }

        return hasProgress;
    }

    // Without a callback ID, so that only the ACK confirms it.
    private async Task SendFinalStopAsync()
    {
        using var limit = new CancellationTokenSource(NetworkOperationLimits.Cleanup, Network.Options.TimeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, Aborted);
        for (var attempt = 1; attempt <= FinalStopAttempts && !limit.IsCancellationRequested; attempt++)
        {
            try
            {
                await Network.Driver.SendWithoutResponseAsync(_function, NetworkManagementFrames.Stop(0), claim: null, linked.Token).ConfigureAwait(false);
                _isStopConfirmed = true;
                return;
            }
            catch (Exception exception) when (exception is ZWaveTimeoutException or ZWaveControllerException || (exception is OperationCanceledException && !Aborted.IsCancellationRequested))
            {
                Network.Logger.TryLog(LogLevel.Debug, exception, "Attempt {Attempt} of the final STOP of {Kind} failed.", attempt, Kind);
            }
        }

        Network.Logger.TryLog(LogLevel.Warning, null, "The controller did not confirm the final STOP of {Kind}, so no node can be added or removed until a later connection confirms it.", Kind);
    }

    // Returns the next input without the frames to ignore, or null once the deadline passed.
    private async Task<NetworkOperationInput?> ReadAsync(OperationDeadline? deadline)
    {
        while (true)
        {
            var input = await Inputs.ReadAsync(deadline, Aborted).ConfigureAwait(false);
            if (input is not FrameInput { Frame: var frame })
            {
                return input;
            }

            if (_callbacks.Accept(frame) is { } callback)
            {
                return callback;
            }
        }
    }

    // Never faults: the loop reads the failure.
    private async Task SendAsync(RequestClaim claim, byte[] payload)
    {
        Exception? failure = null;
        try
        {
            await Network.Driver.SendWithoutResponseAsync(_function, payload, claim, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            failure = exception;
        }

        Inputs.Post(new RequestCompletedInput(claim, failure));
    }
}
