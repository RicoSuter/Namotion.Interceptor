namespace Namotion.Devices.Matter.HomeBlaze.Controller;

/// <summary>The connection state of a controller as its components show it.</summary>
internal static class MatterConnectionStatus
{
    /// <summary>Gets why the controller is not connected, or null while it is connected or has no reason to show.</summary>
    public static string? GetDisconnectedReason(MatterController controller)
        => !controller.IsConnected && controller.StatusMessage is { Length: > 0 } statusMessage ? statusMessage : null;
}
