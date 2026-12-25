using Namotion.Matter;

namespace Namotion.Devices.Matter.Commissioning;

/// <summary>How to commission a device with a pairing code, or why it cannot be commissioned yet.</summary>
/// <param name="NetworkOnly">Whether to find the device only on the IP network, without Bluetooth.</param>
/// <param name="Capabilities">How the code says the device can be found, over all its payloads, or null when it does not say; a manual code does not.</param>
/// <param name="ProblemKind">Why commissioning cannot start, or null when it can.</param>
/// <param name="Problem">Why commissioning cannot start, in plain words; set exactly when <paramref name="ProblemKind"/> is.</param>
/// <param name="Payloads">The decoded code, one payload per device it encodes.</param>
public sealed record MatterCommissioningPlan(
    bool NetworkOnly,
    MatterDiscoveryCapabilities? Capabilities,
    MatterCommissioningProblem? ProblemKind,
    string? Problem,
    IReadOnlyList<MatterOnboardingPayload> Payloads);
