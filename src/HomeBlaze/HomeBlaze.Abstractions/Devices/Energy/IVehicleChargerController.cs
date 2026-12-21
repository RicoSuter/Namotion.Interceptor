using System.ComponentModel;

using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Abstractions.Devices.Energy;

/// <summary>
/// Pauses and resumes the charging of an electric vehicle charger. A command without effect, such as pausing a paused charger or one without a vehicle, or
/// resuming one that charges, changes nothing. It succeeds, or throws <see cref="InvalidOperationException"/> when the charger refuses it.
/// </summary>
/// <remarks>
/// A controller decides from <see cref="IVehicleChargerState.IsPaused"/> and <see cref="IChargingState.IsPluggedIn"/>, not from the outcome of a command.
/// A command can complete before the state shows its effect.
/// </remarks>
[SubjectAbstraction]
[Description("Pauses and resumes the charging of a vehicle charger.")]
public interface IVehicleChargerController
{
    /// <summary>
    /// Pauses charging, so that the vehicle gets no power until <see cref="ResumeChargingAsync"/>. The limit of the charging current is kept.
    /// </summary>
    /// <exception cref="InvalidOperationException">The command was not sent or not confirmed. An unconfirmed command may still take effect.</exception>
    /// <exception cref="OperationCanceledException">The caller canceled. The command may still take effect.</exception>
    [Operation(Title = "Pause Charging", Icon = "Pause")]
    [Category("Charging")]
    Task PauseChargingAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Resumes paused charging, with the limit of the charging current that is set.
    /// </summary>
    /// <exception cref="InvalidOperationException">The command was not sent or not confirmed. An unconfirmed command may still take effect.</exception>
    /// <exception cref="OperationCanceledException">The caller canceled. The command may still take effect.</exception>
    [Operation(Title = "Resume Charging", Icon = "PlayArrow")]
    [Category("Charging")]
    Task ResumeChargingAsync(CancellationToken cancellationToken);
}
