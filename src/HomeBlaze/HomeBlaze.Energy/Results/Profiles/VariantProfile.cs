using System.Collections.Immutable;

namespace HomeBlaze.Energy.Results.Profiles;

/// <summary>
/// The course of one variant of the house over a day, in the intervals of its <see cref="DayProfile"/>.
/// </summary>
/// <param name="BatteryLevel">Level from 0 to 1 of the battery, 0 without a battery.</param>
/// <param name="Loads">The loads, in the order of the loads in the options.</param>
public sealed record VariantProfile(
    ImmutableArray<float> BatteryLevel,
    ImmutableArray<LoadProfile> Loads);
