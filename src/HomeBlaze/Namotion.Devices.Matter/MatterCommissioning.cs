using Namotion.Matter;

namespace Namotion.Devices.Matter;

/// <summary>How to commission a device with a pairing code, or why it cannot be commissioned yet.</summary>
/// <param name="NetworkOnly">Whether to find the device only on the IP network, without Bluetooth.</param>
/// <param name="Capabilities">How the code says the device can be found, over all its payloads, or null when it does not say; a manual code does not.</param>
/// <param name="Problem">Why commissioning cannot start, in plain words, or null when it can.</param>
/// <param name="Payloads">The decoded code, one payload per device it encodes.</param>
public sealed record MatterCommissioningPlan(bool NetworkOnly, MatterDiscoveryCapabilities? Capabilities, string? Problem, IReadOnlyList<MatterOnboardingPayload> Payloads);

/// <summary>Decides how to commission a device and explains commissioning failures.</summary>
internal static class MatterCommissioning
{
    private const string InvalidCodeMessage = "The pairing code is not valid.";
    private const string MissingCredentialsMessage = "The device is added over Bluetooth and needs Wi-Fi credentials or a Thread dataset. Set them first.";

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

        return plan.Problem switch
        {
            MissingCredentialsMessage => plan with { Problem = "The device is added over Bluetooth and needs Wi-Fi credentials or the Thread network of the border router. " + threadEntryProblem },
            null when serverInfo.ThreadCredentialsSet => plan with { Problem = threadEntryProblem },
            _ => plan
        };
    }

    /// <summary>
    /// Plans commissioning from the decoded code and the controller's information: only on the network when the
    /// controller has no Bluetooth or the code names only the network; a code that names only Bluetooth needs Bluetooth
    /// and Wi-Fi credentials or a Thread dataset, and one that names neither, such as only the device's own Wi-Fi access
    /// point, cannot be commissioned.
    /// </summary>
    /// <param name="payloads">The decoded code.</param>
    /// <param name="serverInfo">The controller's information.</param>
    public static MatterCommissioningPlan Plan(IReadOnlyList<MatterOnboardingPayload> payloads, MatterServerInfo serverInfo)
    {
        if (payloads.Count == 0 || payloads.Any(payload => payload.DiscoveryCapabilities is null))
        {
            return new MatterCommissioningPlan(!serverInfo.BluetoothEnabled, Capabilities: null, Problem: null, payloads);
        }

        var capabilities = payloads.Aggregate(MatterDiscoveryCapabilities.None, (all, payload) => all | payload.DiscoveryCapabilities!.Value);
        var onNetwork = (capabilities & MatterDiscoveryCapabilities.OnNetwork) != 0;
        var bluetooth = (capabilities & MatterDiscoveryCapabilities.Bluetooth) != 0;
        if (!onNetwork)
        {
            if (!bluetooth)
            {
                return new MatterCommissioningPlan(false, capabilities, "The code names neither Bluetooth nor the network, which the Matter server needs to find the device.", payloads);
            }

            if (!serverInfo.BluetoothEnabled)
            {
                return new MatterCommissioningPlan(false, capabilities, "The device can only be added over Bluetooth, which the Matter server does not have.", payloads);
            }

            if (!serverInfo.WifiCredentialsSet && !serverInfo.ThreadCredentialsSet)
            {
                return new MatterCommissioningPlan(false, capabilities, MissingCredentialsMessage, payloads);
            }
        }

        return new MatterCommissioningPlan(!serverInfo.BluetoothEnabled || !bluetooth, capabilities, Problem: null, payloads);
    }

    /// <summary>Gets why a commissioning request failed, in plain words.</summary>
    /// <param name="exception">The failure.</param>
    /// <param name="isUserError">Whether the code or the device's state caused it, which the user fixes.</param>
    public static string GetFailureMessage(MatterException exception, out bool isUserError)
    {
        (var message, isUserError) = exception.ErrorCode == MatterErrorCode.InvalidArguments
            ? (InvalidCodeMessage, true)
            : exception.CommissioningFailureReason switch
            {
                MatterCommissioningFailureReason.InvalidPayload => (InvalidCodeMessage, true),
                MatterCommissioningFailureReason.NotDiscovered => ("No device found. Is it in pairing mode and on the same network?", true),
                MatterCommissioningFailureReason.PasscodeMismatch => ("The device rejected the pairing code.", true),
                MatterCommissioningFailureReason.AttestationRejected => ("The device's certificates were not accepted.", false),
                MatterCommissioningFailureReason.Timeout => ("The device did not respond in time.", false),
                _ => ("The device could not be added.", false)
            };
        return message;
    }
}
