using Namotion.Matter;

namespace Namotion.Devices.Matter;

/// <summary>How to commission a device with a pairing code, or why it cannot be commissioned yet.</summary>
/// <param name="NetworkOnly">Whether to find the device only on the IP network, without Bluetooth.</param>
/// <param name="IsMethodKnown">Whether the code states how the device can be found; a manual code does not.</param>
/// <param name="Problem">Why commissioning cannot start, in plain words, or null when it can.</param>
/// <param name="Payloads">The decoded code, one payload per device it encodes.</param>
public sealed record MatterCommissioningPlan(bool NetworkOnly, bool IsMethodKnown, string? Problem, IReadOnlyList<MatterOnboardingPayload> Payloads);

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
            return new MatterCommissioningPlan(!serverInfo.BluetoothEnabled, IsMethodKnown: false, Problem: null, payloads);
        }

        var capabilities = payloads.Aggregate(MatterDiscoveryCapabilities.None, (all, payload) => all | payload.DiscoveryCapabilities!.Value);
        var onNetwork = (capabilities & MatterDiscoveryCapabilities.OnNetwork) != 0;
        var bluetooth = (capabilities & MatterDiscoveryCapabilities.Bluetooth) != 0;
        if (bluetooth && !onNetwork)
        {
            if (!serverInfo.BluetoothEnabled)
            {
                return new MatterCommissioningPlan(false, true, "The device can only be added over Bluetooth, which the Matter server does not have.", payloads);
            }

            if (!serverInfo.WifiCredentialsSet && !serverInfo.ThreadCredentialsSet)
            {
                return new MatterCommissioningPlan(false, true, "The device is added over Bluetooth and needs Wi-Fi credentials or a Thread dataset. Set them first.", payloads);
            }
        }

        return new MatterCommissioningPlan(!serverInfo.BluetoothEnabled || !bluetooth, IsMethodKnown: true, Problem: null, payloads);
    }

    /// <summary>Gets whether a commissioning request failed because of the code or the device's state, which the user fixes.</summary>
    public static bool IsUserError(MatterException exception)
        => exception.ErrorCode == MatterErrorCode.InvalidArguments ||
           exception.CommissioningFailureReason is MatterCommissioningFailureReason.InvalidPayload
               or MatterCommissioningFailureReason.NotDiscovered
               or MatterCommissioningFailureReason.PasscodeMismatch;

    /// <summary>Gets why a commissioning request failed, in plain words.</summary>
    public static string GetFailureMessage(MatterException exception)
        => exception.ErrorCode == MatterErrorCode.InvalidArguments
            ? InvalidCodeMessage
            : exception.CommissioningFailureReason switch
            {
                MatterCommissioningFailureReason.InvalidPayload => InvalidCodeMessage,
                MatterCommissioningFailureReason.NotDiscovered => "No device found. Is it in pairing mode and on the same network?",
                MatterCommissioningFailureReason.PasscodeMismatch => "The device rejected the pairing code.",
                MatterCommissioningFailureReason.AttestationRejected => "The device's certificates were not accepted.",
                MatterCommissioningFailureReason.Timeout => "The device did not respond in time.",
                _ => "The device could not be added."
            };
}
