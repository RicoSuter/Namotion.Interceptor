using Namotion.Matter;

namespace Namotion.Devices.Matter.Commissioning;

/// <summary>Decides how to commission a device and explains commissioning failures.</summary>
internal static class MatterCommissioning
{
    private const string InvalidCodeMessage = "The pairing code is not valid.";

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

    /// <summary>Gets why a commissioning request failed, in plain words.</summary>
    /// <param name="exception">The failure.</param>
    /// <param name="searchedBluetooth">Whether the server also searched for the device over Bluetooth.</param>
    public static string GetFailureMessage(MatterException exception, bool searchedBluetooth)
        => exception.ErrorCode == MatterErrorCode.InvalidArguments
            ? InvalidCodeMessage
            : exception.CommissioningFailureReason switch
            {
                MatterCommissioningFailureReason.InvalidPayload => InvalidCodeMessage,
                MatterCommissioningFailureReason.NotDiscovered when searchedBluetooth => "No device found. Is it in pairing mode, and on the same network or close to the Matter server's Bluetooth adapter?",
                MatterCommissioningFailureReason.NotDiscovered => "No device found. Is it in pairing mode and on the same network?",
                MatterCommissioningFailureReason.PasscodeMismatch => "The device rejected the pairing code.",
                MatterCommissioningFailureReason.AttestationRejected => "The device's certificates were not accepted.",
                MatterCommissioningFailureReason.Timeout => "The device did not respond in time.",
                _ => "The device could not be added."
            };
}
