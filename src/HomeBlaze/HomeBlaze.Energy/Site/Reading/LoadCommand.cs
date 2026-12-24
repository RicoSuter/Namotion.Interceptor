using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Site.Reading;

/// <summary>
/// The last setpoint that was sent to a load.
/// </summary>
/// <param name="Setpoint">The setpoint.</param>
/// <param name="SentAt">When sending it ended, also when it was not confirmed.</param>
internal sealed record LoadCommand(LoadSetpoint Setpoint, DateTimeOffset SentAt);
