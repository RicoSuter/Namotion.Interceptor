using Namotion.Matter;

namespace Namotion.Devices.Matter;

/// <summary>How to commission a device with a pairing code, or why it cannot be commissioned yet.</summary>
/// <param name="NetworkOnly">Whether to find the device only on the IP network, without Bluetooth.</param>
/// <param name="IsMethodKnown">Whether the code states how the device can be found; a manual code does not.</param>
/// <param name="Problem">Why commissioning cannot start, in plain words, or null when it can.</param>
/// <param name="Payloads">The decoded code, one payload per device it encodes.</param>
public sealed record MatterCommissioningPlan(bool NetworkOnly, bool IsMethodKnown, string? Problem, IReadOnlyList<MatterOnboardingPayload> Payloads);

/// <summary>Decides how to commission a device and explains commissioning failures.</summary>
public static class MatterCommissioning
{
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

    /// <summary>Commissions a device; the node then arrives as a node added event. Canceling only stops waiting.</summary>
    /// <exception cref="InvalidOperationException">Commissioning failed; the message says why in plain words.</exception>
    public static async Task CommissionAsync(IMatterController connection, string code, bool networkOnly, CancellationToken cancellationToken)
    {
        try
        {
            await connection.CommissionAsync(code, networkOnly, cancellationToken);
        }
        catch (MatterException exception)
        {
            throw new InvalidOperationException(GetFailureMessage(exception.CommissioningFailureReason), exception);
        }
    }

    /// <summary>Decodes a code without contacting the device and plans its commissioning.</summary>
    public static async Task<MatterCommissioningPlan> PlanAsync(IMatterController connection, string code, CancellationToken cancellationToken)
        => Plan(await connection.ParseOnboardingPayloadAsync(code, cancellationToken), connection.ServerInfo);

    /// <summary>Plans commissioning from the code and commissions the device.</summary>
    /// <exception cref="InvalidOperationException">The device cannot be commissioned yet, or commissioning failed.</exception>
    public static async Task CommissionDeviceAsync(IMatterController connection, string code, CancellationToken cancellationToken)
    {
        var plan = await PlanAsync(connection, code, cancellationToken);
        if (plan.Problem is { } problem)
        {
            throw new InvalidOperationException(problem);
        }

        await CommissionAsync(connection, code, plan.NetworkOnly, cancellationToken);
    }

    /// <summary>Gets a failed commissioning's reason in plain words.</summary>
    public static string GetFailureMessage(MatterCommissioningFailureReason? reason) => reason switch
    {
        MatterCommissioningFailureReason.NotDiscovered => "Device not found, is it in pairing mode?",
        MatterCommissioningFailureReason.PasscodeMismatch => "Wrong pairing code.",
        MatterCommissioningFailureReason.InvalidPayload => "The pairing code is not valid.",
        MatterCommissioningFailureReason.AttestationRejected => "The device's certificates were not accepted.",
        MatterCommissioningFailureReason.Timeout => "The device was found but did not answer in time.",
        _ => "Commissioning failed."
    };
}
