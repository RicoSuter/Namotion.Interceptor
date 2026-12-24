namespace HomeBlaze.Energy.Allocation.Decisions;

/// <summary>
/// The reason of a decision, as data.
/// </summary>
/// <param name="Kind">Why the load got its setpoint.</param>
/// <param name="Until">
/// When the delay behind the reason ends. Set for <see cref="LoadReasonKind.StartingSoon"/>, <see cref="LoadReasonKind.StoppingSoon"/>,
/// <see cref="LoadReasonKind.KeptRunning"/> and <see cref="LoadReasonKind.WaitingAfterStop"/>, otherwise null.
/// </param>
public sealed record LoadReason(LoadReasonKind Kind, DateTimeOffset? Until = null);
