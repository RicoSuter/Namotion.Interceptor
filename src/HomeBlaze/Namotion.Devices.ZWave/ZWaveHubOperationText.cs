using Namotion.ZWave;

namespace Namotion.Devices.ZWave;

/// <summary>
/// The texts of a hub's operations for users. They never contain the home ID.
/// </summary>
internal static class ZWaveHubOperationText
{
    /// <summary>The description of removing a device, which its confirmation shows.</summary>
    public const string RemoveDescription =
        "Makes the stick wait 60 seconds for a device to remove, also one of another network: start the removal on the device, as its manual describes. " + NumberWarning;

    /// <summary>The description of removing a failed device, which its confirmation shows.</summary>
    public const string RemoveFailedDescription =
        "Removes a device that is lost or broken. For any other device, use Start Removing Device of the hub. If this device is ever used again, reset it first. " + NumberWarning;

    /// <summary>What is added to a result when the deletion because of it is not saved.</summary>
    public const string DeletionNotSaved = " The deletion of the old name and hidden setting is not saved, see the log.";

    private const string NumberWarning =
        "If its number is reused, pages and automations that use this device show or control the new one, so update them before you add another device.";

    /// <summary>Gets why no operation can be started, or null when one can.</summary>
    /// <param name="isConnected">Whether the hub is connected and not about to connect again.</param>
    /// <param name="matchesHomeId">Whether the configured home ID is set and the stick's.</param>
    /// <param name="state">The state of the SDK, or null without a connection.</param>
    /// <param name="isBusy">Whether an operation of the hub or the reconnect after it is not complete.</param>
    /// <param name="mayStillRemove">Whether the stick may still remove a failed device, as the result was unclear.</param>
    public static string? GetBlockedReason(bool isConnected, bool matchesHomeId, ZWaveNetworkManagementState? state, bool isBusy, bool mayStillRemove)
    {
        if (isBusy)
        {
            return "Another operation or the reconnect after it is not complete.";
        }

        if (!isConnected || state is null)
        {
            return "The Z-Wave stick is not connected.";
        }

        if (!matchesHomeId)
        {
            return "The stick belongs to another network than the configured one, or none is configured.";
        }

        return state switch
        {
            ZWaveNetworkManagementState.Ready => mayStillRemove ? "The stick may still remove a failed device. Try again in about 2 minutes." : null,
            ZWaveNetworkManagementState.Blocked => "The stick did not confirm STOP. Reconnect the hub.",
            ZWaveNetworkManagementState.Running => "Another operation or the reconnect after it is not complete.",
            _ => "The stick does not support it."
        };
    }

    /// <summary>Gets the text of a result.</summary>
    public static string GetResult(ZWaveHubOperation operation, ZWaveNetworkOperationResult result)
    {
        var text = DescribeOutcome(result);
        if (!result.IsStopConfirmed)
        {
            text += " The stick did not confirm STOP, so devices can be added and removed only once a later connection confirmed it.";
        }

        return operation.DeletionSave is { IsCompletedSuccessfully: true, Result: false } ? text + DeletionNotSaved : text;
    }

    private static string DescribeOutcome(ZWaveNetworkOperationResult result) =>
        result.Outcome switch
        {
            ZWaveNetworkOperationOutcome.Added => GetAdded(result),
            ZWaveNetworkOperationOutcome.AlreadyInNetwork => $"Device {result.NodeId} is already in this network. Nothing was changed. If it doesn't work, use Interview Again.",
            ZWaveNetworkOperationOutcome.Removed => $"Device {result.NodeId} was removed.",
            ZWaveNetworkOperationOutcome.ForeignDeviceReset => GetForeignDeviceReset(result),
            ZWaveNetworkOperationOutcome.NoDevice => "No device was found.",
            ZWaveNetworkOperationOutcome.NotRemoved => $"Device {result.NodeId} was not removed, because it answered or the stick could not remove it.",
            _ => "The result is unclear, so nothing was deleted because of it. The hub reads the device list again."
        };

    private static string GetAdded(ZWaveNetworkOperationResult result)
    {
        var text = $"Device {result.NodeId} was added without encryption (no S0/S2).";
        return result.IsController ? $"{text} It is a controller, which isn't supported. Remove it again." : text;
    }

    private static string GetForeignDeviceReset(ZWaveNetworkOperationResult result) =>
        result.NodeId is { } nodeId
            ? $"The stick removed a device with number {nodeId}, but device {nodeId} is still in this network. It may belong to another network, so nothing was deleted here."
            : "The stick reset a device that is not in this network. It can be added now.";
}
