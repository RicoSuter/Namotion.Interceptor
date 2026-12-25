using Microsoft.Extensions.Logging;
using Namotion.Matter;

namespace Namotion.Devices.Matter.Commissioning;

/// <summary>
/// Decides how to commission a device, explains commissioning failures, and runs the commissioning requests of a
/// controller, tracking each until the server answers or the connection ends, also after its caller stopped waiting: the
/// server keeps commissioning for up to about 3 minutes, and the device stays busy meanwhile.
/// </summary>
/// <param name="logger">The logger of the controller.</param>
internal sealed class MatterCommissioning(ILogger logger)
{
    /// <summary>The message of a commissioning that failed while another commissioning still runs.</summary>
    public const string PreviousCommissioningRunningMessage = "The previous commissioning is still running.";

    private const string InvalidCodeMessage = "The pairing code is not valid.";

    // The requests the server has not answered yet, also those whose callers stopped waiting.
    private int _runningCount;

    /// <summary>
    /// Plans commissioning from the decoded code and the controller's information: only on the network when the
    /// controller has no Bluetooth or the code names only the network; a code that names only Bluetooth needs Bluetooth
    /// and Wi-Fi credentials or a Thread dataset.
    /// </summary>
    public static MatterCommissioningPlan Plan(IReadOnlyList<MatterOnboardingPayload> payloads, MatterServerInfo serverInfo)
    {
        if (payloads.Count == 0 || payloads.Any(payload => payload.DiscoveryCapabilities is null))
        {
            return new MatterCommissioningPlan(!serverInfo.BluetoothEnabled, Capabilities: null, ProblemKind: null, Problem: null, payloads);
        }

        var capabilities = payloads.Aggregate(MatterDiscoveryCapabilities.None, (all, payload) => all | payload.DiscoveryCapabilities!.Value);
        var onNetwork = (capabilities & MatterDiscoveryCapabilities.OnNetwork) != 0;
        var bluetooth = (capabilities & MatterDiscoveryCapabilities.Bluetooth) != 0;
        if (bluetooth && !onNetwork)
        {
            if (!serverInfo.BluetoothEnabled)
            {
                return new MatterCommissioningPlan(false, capabilities, MatterCommissioningProblem.BluetoothNotAvailable,
                    "The device can only be added over Bluetooth, which the Matter server does not have.", payloads);
            }

            if (!serverInfo.WifiCredentialsSet && !serverInfo.ThreadCredentialsSet)
            {
                return new MatterCommissioningPlan(false, capabilities, MatterCommissioningProblem.CredentialsMissing,
                    "The device is added over Bluetooth and needs Wi-Fi credentials or a Thread dataset. Set them first.", payloads);
            }
        }

        return new MatterCommissioningPlan(!serverInfo.BluetoothEnabled || !bluetooth, capabilities, ProblemKind: null, Problem: null, payloads);
    }

    /// <summary>Gets whether a commissioning request failed for its code alone, before the server contacted a device.</summary>
    public static bool IsInvalidCode(MatterException exception)
        => exception.ErrorCode == MatterErrorCode.InvalidArguments || exception.CommissioningFailureReason == MatterCommissioningFailureReason.InvalidPayload;

    /// <summary>Gets why a commissioning request failed, in plain words.</summary>
    /// <param name="exception">The failure.</param>
    /// <param name="isUserError">Whether the code or the device's state caused it, which the user fixes.</param>
    public static string GetFailureMessage(MatterException exception, out bool isUserError)
    {
        (var message, isUserError) = IsInvalidCode(exception)
            ? (InvalidCodeMessage, true)
            : exception.CommissioningFailureReason switch
            {
                MatterCommissioningFailureReason.NotDiscovered => ("No device found. Is it in pairing mode and on the same network?", true),
                MatterCommissioningFailureReason.PasscodeMismatch => ("The device rejected the pairing code.", true),
                MatterCommissioningFailureReason.AttestationRejected => ("The device's certificates were not accepted.", false),
                MatterCommissioningFailureReason.Timeout => ("The device did not respond in time.", false),
                _ => ("The device could not be added.", false)
            };
        return message;
    }

    /// <summary>Runs a commissioning request and waits for it; canceling only stops waiting, the request keeps running.</summary>
    /// <param name="request">The request, sent without the caller's cancellation, with the node ID as its result.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    /// <returns>The node ID of the commissioned device.</returns>
    /// <exception cref="InvalidOperationException">
    /// Commissioning failed; the message says why in plain words, or that the previous commissioning is still running when
    /// another one had not ended, unless the code itself is not valid.
    /// </exception>
    public async Task<ulong> RunAsync(Task<ulong> request, CancellationToken cancellationToken)
    {
        var commissioning = TrackAsync(request);
        try
        {
            return await commissioning.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _ = ObserveAsync(commissioning);
            throw;
        }
        catch (MatterException exception)
        {
            // This request no longer counts, so a count above zero is another commissioning the device may still be busy with.
            var message = LogFailure(exception);
            var isOtherRunning = Volatile.Read(ref _runningCount) > 0 && !IsInvalidCode(exception);
            throw new InvalidOperationException(isOtherRunning ? PreviousCommissioningRunningMessage : message, exception);
        }
    }

    /// <summary>
    /// Logs a failed commissioning request, a user error without the stack trace, and returns why it failed in plain words.
    /// </summary>
    public string LogFailure(MatterException exception)
    {
        var message = GetFailureMessage(exception, out var isUserError);
        if (isUserError)
        {
            logger.LogInformation("Commissioning a Matter device failed: {Reason} The Matter server reported: {Details}", message, exception.Message);
        }
        else
        {
            logger.LogWarning(exception, "Commissioning a Matter device failed.");
        }

        return message;
    }

    private async Task<ulong> TrackAsync(Task<ulong> request)
    {
        Interlocked.Increment(ref _runningCount);
        try
        {
            return await request;
        }
        finally
        {
            Interlocked.Decrement(ref _runningCount);
        }
    }

    /// <summary>Logs the outcome of a request that its caller stopped waiting for.</summary>
    private async Task ObserveAsync(Task<ulong> commissioning)
    {
        try
        {
            var nodeId = await commissioning;
            logger.LogInformation("Commissioning Matter node {NodeId} succeeded after its caller stopped waiting.", nodeId);
        }
        catch (MatterException exception)
        {
            LogFailure(exception);
        }
        catch (InvalidOperationException)
        {
            // The connection ended, which the controller's status reports.
        }
    }
}
