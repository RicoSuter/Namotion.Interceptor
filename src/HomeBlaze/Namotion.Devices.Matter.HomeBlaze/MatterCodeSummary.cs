using System.Globalization;
using Namotion.Matter;

namespace Namotion.Devices.Matter.HomeBlaze;

/// <summary>What a decoded pairing code reveals about the device and how it will be searched, in plain words.</summary>
/// <param name="Identity">The vendor and product IDs the code states, or null when it states none.</param>
/// <param name="Method">
/// How the device can be found and where the Matter server searches it, or null when the code names neither Bluetooth
/// nor the network, which the plan's problem says.
/// </param>
internal sealed record MatterCodeSummary(string? Identity, string? Method)
{
    /// <summary>Describes a commissioning plan.</summary>
    public static MatterCodeSummary Create(MatterCommissioningPlan plan)
    {
        var search = GetSearch(plan);
        if (plan.Capabilities is not { } capabilities)
        {
            return new MatterCodeSummary(GetIdentity(plan.Payloads), "The code does not say how the device can be found." + search);
        }

        var bluetooth = (capabilities & MatterDiscoveryCapabilities.Bluetooth) != 0;
        var onNetwork = (capabilities & MatterDiscoveryCapabilities.OnNetwork) != 0;
        if (!bluetooth && !onNetwork)
        {
            return new MatterCodeSummary(GetIdentity(plan.Payloads), null);
        }

        var method = (bluetooth, onNetwork) switch
        {
            (true, true) => "The device can be found over Bluetooth or on the network.",
            (true, false) => "The device can be found over Bluetooth.",
            _ => "The device can be found on the network."
        };

        return new MatterCodeSummary(GetIdentity(plan.Payloads), method + search);
    }

    // A plan with a problem does not start, so it searches nowhere.
    private static string GetSearch(MatterCommissioningPlan plan) => (plan.Problem, plan.NetworkOnly) switch
    {
        (not null, _) => "",
        (null, true) => " The Matter server searches it on the network.",
        _ => " The Matter server searches it over Bluetooth and on the network."
    };

    private static string? GetIdentity(IReadOnlyList<MatterOnboardingPayload> payloads)
    {
        if (payloads is not [{ VendorId: { } vendorId } payload])
        {
            return payloads.Count > 1
                ? string.Create(CultureInfo.InvariantCulture, $"The code holds {payloads.Count} devices.")
                : null;
        }

        return payload.ProductId is { } productId
            ? string.Create(CultureInfo.InvariantCulture, $"Vendor ID 0x{vendorId:X4}, product ID 0x{productId:X4}")
            : string.Create(CultureInfo.InvariantCulture, $"Vendor ID 0x{vendorId:X4}");
    }
}
