namespace HomeBlaze.Samples.Charging;

/// <summary>
/// What a simulated car has reported about itself.
/// </summary>
/// <param name="MeasuredAt">The time in the house.</param>
/// <param name="Level">The charge level from 0 to 1.</param>
/// <param name="IsPluggedIn">Whether it was plugged in.</param>
/// <param name="IsCharging">Whether it charged.</param>
internal sealed record CarReport(DateTimeOffset MeasuredAt, decimal Level, bool IsPluggedIn, bool IsCharging);
