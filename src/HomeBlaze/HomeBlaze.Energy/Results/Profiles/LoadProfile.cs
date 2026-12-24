using System.Collections.Immutable;

namespace HomeBlaze.Energy.Results.Profiles;

/// <summary>
/// The course of a load over a day, in the intervals of its <see cref="DayProfile"/>.
/// </summary>
/// <param name="LoadId">The identifier of the charger.</param>
/// <param name="Power">Power in W that the load draws.</param>
/// <param name="Periods">When a car was plugged in or charged, in their order and with the exact times. Nothing is recorded between two periods with a gap.</param>
public sealed record LoadProfile(string LoadId, ImmutableArray<float> Power, ImmutableArray<LoadPeriod> Periods);
