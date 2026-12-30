using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Devices;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;
using Namotion.ZWave;

namespace Namotion.Devices.ZWave;

// Adding and removing devices, whose logic is in ZWaveHubOperations, which also writes the state, and reading the link
// diagnostics of all devices.
public partial class ZWaveHub : IPairingController
{
    /// <inheritdoc />
    [State(IsDiscrete = true, Position = 190)]
    [Category("Pairing")]
    public partial bool? IsPairing { get; internal set; }

    /// <summary>Gets whether a device is added or removed, until the result has been handled.</summary>
    [State(IsDiscrete = true, Position = 191)]
    [Category("Pairing")]
    public partial ZWaveHubOperationKind CurrentOperation { get; internal set; }

    /// <summary>Gets the step of <see cref="CurrentOperation"/>, or null without one.</summary>
    [State(IsDiscrete = true, Position = 192)]
    [Category("Pairing")]
    public partial ZWaveNetworkOperationStep? OperationStep { get; internal set; }

    /// <summary>Gets when the stick stops waiting for a device, or null while it does not wait for one.</summary>
    [State(Position = 193)]
    [Category("Pairing")]
    public partial DateTimeOffset? OperationDeadline { get; internal set; }

    /// <summary>Gets the result of the last operation since the start of the application.</summary>
    [State(Position = 194)]
    [Category("Pairing")]
    public partial string? LastOperationResult { get; internal set; }

    /// <summary>Gets when the last operation ended.</summary>
    [State(Position = 195)]
    [Category("Pairing")]
    public partial DateTimeOffset? LastOperationTime { get; internal set; }

    /// <summary>Gets why no device can be added or removed now, or null when one can, if the stick supports it.</summary>
    [Derived]
    [State(Position = 196)]
    [Category("Pairing")]
    public string? OperationBlockedReason => ZWaveHubOperationText.GetBlockedReason(
        IsConnected,
        HomeId is { } homeId && homeId == ConnectedHomeId,
        NetworkManagementState,
        CurrentOperation != ZWaveHubOperationKind.None || IsReconnectPending,
        MayStillRemoveDevice);

    [Derived]
    [PropertyAttribute("StartPairing", KnownAttributes.IsEnabled)]
    public bool StartPairing_IsEnabled =>
        (OperationController?.SupportsAddNode == true && OperationBlockedReason is null) ||
        this is { CurrentOperation: ZWaveHubOperationKind.AddingDevice, OperationStep: ZWaveNetworkOperationStep.Starting } or { IsPairing: true };

    [Derived]
    [PropertyAttribute("StopPairing", KnownAttributes.IsEnabled)]
    public bool StopPairing_IsEnabled => CurrentOperation == ZWaveHubOperationKind.AddingDevice || IsRestartingPairing;

    [Derived]
    [PropertyAttribute("StartRemovingDevice", KnownAttributes.IsEnabled)]
    public bool StartRemovingDevice_IsEnabled => OperationController?.SupportsRemoveNode == true && OperationBlockedReason is null;

    [Derived]
    [PropertyAttribute("StopRemovingDevice", KnownAttributes.IsEnabled)]
    public bool StopRemovingDevice_IsEnabled => CurrentOperation == ZWaveHubOperationKind.RemovingDevice;

    [Derived]
    [PropertyAttribute("ReadAllLinkDiagnostics", KnownAttributes.IsEnabled)]
    public bool ReadAllLinkDiagnostics_IsEnabled => IsConnected && HasLink();

    /// <summary>Gets or sets the connected controller, or null; tracked, unlike <see cref="Controller"/>, for the derived properties.</summary>
    internal partial ZWaveController? OperationController { get; set; }

    internal partial ZWaveNetworkManagementState? NetworkManagementState { get; set; }

    internal partial bool IsReconnectPending { get; set; }

    /// <summary>Gets or sets whether a call restarts pairing, also between the two operations.</summary>
    internal partial bool IsRestartingPairing { get; set; }

    /// <summary>Gets or sets whether the stick may still remove a failed device, as the result was unclear.</summary>
    internal partial bool MayStillRemoveDevice { get; set; }

    /// <summary>Gets whether the removal of a failed device can be started now.</summary>
    internal bool CanRemoveFailedDevice => OperationController?.SupportsRemoveFailedNode == true && OperationBlockedReason is null;

    internal ZWaveHubOperations Operations { get; }

    /// <summary>
    /// Makes the stick wait for a device to add without encryption (no S0/S2), and returns once it is ready. Null waits 60
    /// seconds, which is also the longest time. While pairing runs and no device was found, another call stops it once the
    /// stick is ready, and starts it again with the new duration. The last such call counts, and
    /// <see cref="StopPairingAsync"/> prevents the new start. <see cref="LastOperationResult"/> shows the result.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="duration"/> is zero or negative, also when pairing can't start.</exception>
    /// <exception cref="InvalidOperationException">
    /// It can't start, see <see cref="OperationBlockedReason"/>, or pairing was stopped before the stick was ready. Or it can't
    /// start again: a device was found, which the stick finishes, the result of the stopped pairing is unclear, stopping takes
    /// longer than 10 s and goes on, the hub closed the connection, or another call stopped pairing or started an operation.
    /// </exception>
    /// <exception cref="ZWaveException">The stick did not start; the hub makes sure that it stops.</exception>
    /// <exception cref="ObjectDisposedException">The hub closed the connection while it started, as it stopped.</exception>
    [Operation(Title = "Start Pairing", Icon = "Add", Position = 2, Description = "Makes the stick wait for a device to add without encryption (no S0/S2): start the inclusion on the device, as its manual describes. An empty duration waits 60 seconds, which is also the longest. While the stick waits, this stops it and starts again with the new duration.")]
    [Category("Pairing")]
    public Task StartPairingAsync(TimeSpan? duration, CancellationToken cancellationToken) => Operations.StartPairingAsync(duration, cancellationToken);

    /// <summary>
    /// Stops waiting for a device to add: cancels the start, or returns once the stick was stopped, after at most 10 s.
    /// Returns at once when a device was already found, which the stick finishes, and does nothing when no pairing runs.
    /// Always prevents that a running call of <see cref="StartPairingAsync"/> starts pairing again.
    /// </summary>
    [Operation(Title = "Stop Pairing", Icon = "Stop", Position = 3, Description = "Stops waiting for a device to add. A device that was already found is still finished.")]
    [Category("Pairing")]
    public Task StopPairingAsync(CancellationToken cancellationToken) => Operations.StopAsync(ZWaveHubOperationKind.AddingDevice, cancellationToken);

    /// <summary>
    /// Makes the stick wait 60 seconds for a device to remove, also one of another network, and returns once it is ready.
    /// The hub reconnects afterwards, and <see cref="LastOperationResult"/> shows the result.
    /// </summary>
    /// <exception cref="InvalidOperationException">It can't start, see <see cref="OperationBlockedReason"/>, or it was stopped before the stick was ready.</exception>
    /// <exception cref="ZWaveException">The stick did not start; the hub makes sure that it stops.</exception>
    /// <exception cref="ObjectDisposedException">The hub closed the connection while it started, as it stopped.</exception>
    [Operation(Title = "Start Removing Device", Icon = "Remove", Position = 4, RequiresConfirmation = true, Description = ZWaveHubOperationText.RemoveDescription)]
    [Category("Pairing")]
    public Task StartRemovingDeviceAsync(CancellationToken cancellationToken) => Operations.StartRemovingAsync(cancellationToken);

    /// <summary>Stops waiting for a device to remove, as <see cref="StopPairingAsync"/> does for one to add.</summary>
    [Operation(Title = "Stop Removing Device", Icon = "Stop", Position = 5, Description = "Stops waiting for a device to remove. A device that was already found is still finished.")]
    [Category("Pairing")]
    public Task StopRemovingDeviceAsync(CancellationToken cancellationToken) => Operations.StopAsync(ZWaveHubOperationKind.RemovingDevice, cancellationToken);

    /// <summary>
    /// Reads the route and the neighbors of every device that has <see cref="ZWaveDevice.Link"/> from the stick's memory,
    /// as <see cref="ZWaveDevice.ReadLinkDiagnosticsAsync"/> does: the reads of all devices are requested at once, the stick
    /// reads them one after another, and this returns when all ended, with true when the read of at least one device
    /// returned true. When reads fail, the others still run and the first failure is thrown.
    /// </summary>
    /// <exception cref="InvalidOperationException">The stick is not connected, no device has a link because link diagnostics are off or every device is hidden, a device was removed meanwhile, or the reads of this connection stopped after an unexpected error, which is logged.</exception>
    /// <exception cref="ObjectDisposedException">The hub closed the connection while the reads ran, as it reconnected or stopped.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed while the reads ran.</exception>
    [Operation(Title = "Read Link Diagnostics", Icon = "Route", Position = 6, Description = "Reads the routes and the neighbors of all devices from the stick's memory, without sending anything to the devices. The result is False when the stick provides neither.")]
    [Category("Diagnostics")]
    public async Task<bool> ReadAllLinkDiagnosticsAsync(CancellationToken cancellationToken)
    {
        if (Controller is null)
        {
            throw new InvalidOperationException("The Z-Wave stick is not connected.");
        }

        var reads = new List<Task<bool>>(Devices.Count);
        foreach (var device in Devices.Values)
        {
            if (device.Link is not null)
            {
                reads.Add(device.ReadLinkDiagnosticsAsync(cancellationToken));
            }
        }

        if (reads.Count == 0)
        {
            throw new InvalidOperationException("No device has link diagnostics: they are off, the stick has not connected yet, or every device is hidden.");
        }

        return (await Task.WhenAll(reads)).Contains(true);
    }

    // Follows the connection, not the configured flag, which a change applies only at the reconnect.
    private bool HasLink() => Devices.Values.Any(static device => device.Link is not null);

    private void OnNetworkManagementStateChanged(object? sender, EventArgs eventArgs) => Operations.RefreshState();
}
