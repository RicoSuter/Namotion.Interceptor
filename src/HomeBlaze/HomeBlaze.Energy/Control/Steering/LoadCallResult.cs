using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Control.Steering;

/// <summary>
/// How a <see cref="LoadCall"/> ended.
/// </summary>
/// <param name="Setpoint">The setpoint of the call.</param>
/// <param name="EndedAt">When it ended.</param>
/// <param name="WasSent">Whether a command was sent, true also when it is not known.</param>
/// <param name="Error">What went wrong, or null.</param>
/// <param name="IsSavingError">Whether the changes of the load could not be saved, so that the device has refused nothing.</param>
internal sealed record LoadCallResult(LoadSetpoint Setpoint, DateTimeOffset EndedAt, bool WasSent, Exception? Error, bool IsSavingError = false);
