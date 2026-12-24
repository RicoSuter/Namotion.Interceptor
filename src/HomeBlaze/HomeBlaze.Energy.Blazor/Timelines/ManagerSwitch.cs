namespace HomeBlaze.Energy.Blazor.Timelines;

/// <summary>
/// A moment in which the real energy manager was switched on or off, so that the two sides of a comparison change their roles.
/// </summary>
/// <param name="Time">When this was.</param>
/// <param name="IsOn">Whether it controls the cars from then on.</param>
public sealed record ManagerSwitch(DateTimeOffset Time, bool IsOn);
