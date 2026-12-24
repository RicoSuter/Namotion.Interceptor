namespace HomeBlaze.Energy.Results.RealManager;

/// <summary>
/// A time in which the energy manager controlled the loads, so that what really happened is the house with the manager.
/// </summary>
/// <param name="From">When it was switched on, or the start of the simulated time when it already was.</param>
/// <param name="To">When it was switched off, or the end of the simulated time while it is still on.</param>
public sealed record ActivePeriod(DateTimeOffset From, DateTimeOffset To);
