using Microsoft.Extensions.Logging;
using Namotion.Matter;

namespace Namotion.Devices.Matter.Commissioning;

/// <summary>
/// Decides how to commission a device, explains commissioning failures, and runs the commissioning requests of a
/// controller.
/// </summary>
internal sealed class MatterCommissioning
{
    /// <summary>The message of a commissioning that failed while a canceled one still runs.</summary>
    public const string PreviousCommissioningRunningMessage = "The previous commissioning is still running.";

    private const string InvalidCodeMessage = "The pairing code is not valid.";
    private const string MissingCredentialsMessage = "The device is added over Bluetooth and needs Wi-Fi credentials or a Thread dataset. Set them first.";

    private readonly ILogger _logger;
    private readonly MatterCanceledCommissionings _canceled;

    /// <param name="logger">The logger of the controller.</param>
    public MatterCommissioning(ILogger logger)
    {
        _logger = logger;
        _canceled = new MatterCanceledCommissionings(logger);
    }

    /// <summary>
    /// Plans commissioning with the controller's Thread dataset. With a border router, that is HomeBlaze's entry. While
    /// that entry is not on the server, Bluetooth is not used for a code that also names the network or does not say,
    /// and a code that names only Bluetooth is refused when the server's default entry holds a dataset, because a Thread
    /// device would join that network. Without a default dataset a Wi-Fi device can still be added.
    /// </summary>
    /// <param name="payloads">The decoded code.</param>
    /// <param name="serverInfo">The controller's information.</param>
    /// <param name="isThreadDatasetSet">Whether the Thread dataset to commission with is set: HomeBlaze's entry with a border router, otherwise the default entry.</param>
    /// <param name="threadEntryProblem">With a border router, why HomeBlaze's entry is not on the server; otherwise null.</param>
    public static MatterCommissioningPlan Plan(
        IReadOnlyList<MatterOnboardingPayload> payloads, MatterServerInfo serverInfo, bool isThreadDatasetSet, string? threadEntryProblem)
    {
        var plan = Plan(payloads, serverInfo with { ThreadCredentialsSet = isThreadDatasetSet });
        if (threadEntryProblem is null || plan.NetworkOnly)
        {
            return plan;
        }

        if (plan.Capabilities is not { } capabilities || (capabilities & MatterDiscoveryCapabilities.OnNetwork) != 0)
        {
            return plan with { NetworkOnly = true };
        }

        return plan.ProblemKind switch
        {
            MatterCommissioningProblem.CredentialsMissing => plan with
            {
                Problem = "The device is added over Bluetooth and needs Wi-Fi credentials or the Thread network of the border router. " + threadEntryProblem
            },
            null when serverInfo.ThreadCredentialsSet => plan with
            {
                ProblemKind = MatterCommissioningProblem.ThreadNetworkNotStored,
                Problem = threadEntryProblem
            },
            _ => plan
        };
    }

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
                return new MatterCommissioningPlan(false, capabilities, MatterCommissioningProblem.CredentialsMissing, MissingCredentialsMessage, payloads);
            }
        }

        return new MatterCommissioningPlan(!serverInfo.BluetoothEnabled || !bluetooth, capabilities, ProblemKind: null, Problem: null, payloads);
    }

    /// <summary>
    /// Gets whether a commissioning request failed with a definitive answer of the code or the device, which a running
    /// commissioning does not cause: an invalid code, a rejected pairing code or rejected certificates.
    /// </summary>
    public static bool IsDefinitiveAnswer(MatterException exception)
        => IsInvalidCode(exception) || exception.CommissioningFailureReason
            is MatterCommissioningFailureReason.PasscodeMismatch or MatterCommissioningFailureReason.AttestationRejected;

    /// <summary>Gets whether a commissioning request failed for its code alone, before the server contacted a device.</summary>
    public static bool IsInvalidCode(MatterException exception)
        => exception.ErrorCode == MatterErrorCode.InvalidArguments || exception.CommissioningFailureReason == MatterCommissioningFailureReason.InvalidPayload;

    /// <summary>Gets why a commissioning request failed, in plain words.</summary>
    /// <param name="exception">The failure.</param>
    /// <param name="searchedBluetooth">Whether the server also searched for the device over Bluetooth.</param>
    /// <param name="isUserError">Whether the code or the device's state caused it, which the user fixes.</param>
    public static string GetFailureMessage(MatterException exception, bool searchedBluetooth, out bool isUserError)
    {
        (var message, isUserError) = IsInvalidCode(exception)
            ? (InvalidCodeMessage, true)
            : exception.CommissioningFailureReason switch
            {
                MatterCommissioningFailureReason.NotDiscovered when searchedBluetooth => ("No device found. Is it in pairing mode, and on the same network or close to the Matter server's Bluetooth adapter?", true),
                MatterCommissioningFailureReason.NotDiscovered => ("No device found. Is it in pairing mode and on the same network?", true),
                MatterCommissioningFailureReason.PasscodeMismatch => ("The device rejected the pairing code.", true),
                MatterCommissioningFailureReason.AttestationRejected => ("The device's certificates were not accepted.", false),
                MatterCommissioningFailureReason.Timeout => ("The device did not respond in time.", false),
                _ => ("The device could not be added.", false)
            };
        return message;
    }

    /// <summary>
    /// Waits for a commissioning request. Canceling only stops waiting: the request keeps running and is tracked until the
    /// server answers it or its connection ends, because the server keeps commissioning for up to about 3 minutes and the
    /// device stays busy meanwhile.
    /// </summary>
    /// <param name="connection">The connection the request is sent on; only canceled requests on it count as still running.</param>
    /// <param name="request">The request, sent without the caller's cancellation, with the node ID as its result.</param>
    /// <param name="searchedBluetooth">Whether the server also searches for the device over Bluetooth.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    /// <returns>The node ID of the commissioned device.</returns>
    /// <exception cref="OperationCanceledException">The wait was canceled; the exception carries <paramref name="cancellationToken"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// Commissioning failed; the message says why in plain words, or, while a canceled request still runs, that the
    /// previous commissioning is still running, unless the code or the device gave a definitive answer.
    /// </exception>
    /// <remarks>Any other exception of the request, such as <see cref="ArgumentException"/>, passes through.</remarks>
    public async Task<ulong> RunAsync(IMatterController connection, Task<ulong> request, bool searchedBluetooth, CancellationToken cancellationToken)
    {
        try
        {
            return await request.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _canceled.Track(connection, request, searchedBluetooth);
            throw;
        }
        catch (MatterException exception)
        {
            var message = LogFailure(exception, searchedBluetooth);
            var isPreviousRunning = _canceled.IsAnyRunning(connection) && !IsDefinitiveAnswer(exception);
            throw new InvalidOperationException(isPreviousRunning ? PreviousCommissioningRunningMessage : message, exception);
        }
    }

    /// <summary>
    /// Logs a failed commissioning request, a user error without the stack trace, and returns why it failed in plain words.
    /// </summary>
    public string LogFailure(MatterException exception, bool searchedBluetooth) => LogFailure(_logger, exception, searchedBluetooth);

    /// <inheritdoc cref="LogFailure(MatterException, bool)"/>
    public static string LogFailure(ILogger logger, MatterException exception, bool searchedBluetooth)
    {
        var message = GetFailureMessage(exception, searchedBluetooth, out var isUserError);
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
}
