namespace Namotion.ZWave.Network;

/// <summary>An immutable snapshot of what a <see cref="ZWaveNetworkOperation"/> shows; the window is null while it is not open.</summary>
internal sealed record NetworkOperationStatus(
    ZWaveNetworkOperationStep Step,
    byte? NodeId,
    bool IsController = false,
    bool IsDeviceFound = false,
    OperationDeadline? Window = null);
