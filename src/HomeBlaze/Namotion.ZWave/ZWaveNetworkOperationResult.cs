namespace Namotion.ZWave;

/// <summary>The result of a <see cref="ZWaveNetworkOperation"/>.</summary>
/// <param name="Outcome">How the operation ended.</param>
/// <param name="NodeId">The last <see cref="ZWaveNetworkOperation.NodeId"/>.</param>
/// <param name="IsController">Whether the added device is a controller.</param>
/// <param name="IsStopConfirmed">
/// Whether the controller acknowledged the last STOP, which is true when none was needed. Otherwise
/// <see cref="ZWaveController.NetworkManagementState"/> is <see cref="ZWaveNetworkManagementState.Blocked"/>. It never
/// changes what the node list proves.
/// </param>
public sealed record ZWaveNetworkOperationResult(ZWaveNetworkOperationOutcome Outcome, byte? NodeId, bool IsController, bool IsStopConfirmed);
