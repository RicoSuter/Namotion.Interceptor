using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Loads;

/// <summary>
/// A load that takes setpoints. Its properties only report and never reach the device. Only <see cref="ApplyAsync"/> sends commands.
/// </summary>
internal interface ISteeredLoad
{
    /// <summary>
    /// Whether the load can draw power now and follows setpoints. Keeps the last value when the device is unreachable for a few minutes, because the delays
    /// of the manager start again for a load that gets ready.
    /// </summary>
    bool IsReady { get; }

    /// <summary>
    /// Whether the device can be reached now. A command that fails without it says nothing about the device.
    /// </summary>
    bool IsAnswering { get; }

    /// <summary>
    /// How full the load is from 0 to 1 as its device knows it, or null when unknown.
    /// </summary>
    decimal? FillLevel { get; }

    /// <summary>
    /// Why the load is not ready, or what keeps a ready one from drawing power, as a sentence for the user. Null when there is nothing to say, never
    /// null for a load that is not ready.
    /// </summary>
    string? StatusReason { get; }

    /// <summary>
    /// Gets what the load can do now and what somebody else has set at its device.
    /// </summary>
    /// <param name="changes">The last saved changes of the device, or <see cref="LoadChanges.None"/>.</param>
    LoadControlStatus GetControlStatus(LoadChanges changes);

    /// <summary>
    /// Gets what the device can draw while it is not steered, with the limit of its owner. Null when it is not known.
    /// </summary>
    /// <param name="changes">The last saved changes of the device, or <see cref="LoadChanges.None"/>.</param>
    LoadPowerModel? GetOwnPowerModel(LoadChanges changes);

    /// <summary>
    /// Brings the device to a setpoint, as far as it is possible now. Call it again with the same setpoint, because some steps have to wait until the
    /// device has reported the one before.
    /// </summary>
    /// <remarks>
    /// The load guarantees:
    /// <list type="bullet">
    /// <item>Everything that is needed to give the device back is passed to <paramref name="saveChangesAsync"/> before the first command.</item>
    /// <item><see cref="LoadSetpointKind.Normal"/> undoes what the load has changed and keeps what somebody else has changed meanwhile, also while the load
    /// is not ready. Each step is tried when another one fails. The changes become <see cref="LoadChanges.None"/> only when the device has reported that
    /// everything is undone.</item>
    /// <item>Changes that cannot be read still prove that the device was steered: it is switched on, its limit is left alone, and the call throws once.</item>
    /// <item><see cref="LoadSetpointKind.Off"/> and <see cref="LoadSetpointKind.Power"/> send nothing to a load that is not ready or when saving fails, and
    /// the device never draws more than the setpoint, except for its minimum.</item>
    /// </list>
    /// The caller runs one call at a time, saves the changes so that a crash cannot lose them, and calls with <see cref="LoadSetpoint.Normal"/> until they are
    /// <see cref="LoadChanges.None"/>, also after a restart.
    /// </remarks>
    /// <param name="setpoint">What is asked of the load.</param>
    /// <param name="changes">What was passed last to <paramref name="saveChangesAsync"/> for this device, or <see cref="LoadChanges.None"/>.</param>
    /// <param name="saveChangesAsync">Saves the changes each time they differ from the last ones. What it throws is thrown to the caller.</param>
    /// <param name="cancellationToken">Cancels the call. A command that was sent may still take effect.</param>
    /// <returns>Whether a command was sent. False also while a step has to wait.</returns>
    /// <exception cref="InvalidOperationException">
    /// Not everything that is possible now was done, for example because the device cannot be reached or a command failed. The message says why.
    /// </exception>
    Task<bool> ApplyAsync(
        LoadSetpoint setpoint, LoadChanges changes, Func<LoadChanges, CancellationToken, Task> saveChangesAsync, CancellationToken cancellationToken);
}
