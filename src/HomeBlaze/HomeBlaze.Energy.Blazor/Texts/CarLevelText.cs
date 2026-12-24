using HomeBlaze.Energy.Loads.Vehicles;

namespace HomeBlaze.Energy.Blazor.Texts;

/// <summary>Says how full a car is and how old this is. Only what is calculated is "about", because a car measures the rest.</summary>
internal static class CarLevelText
{
    // A shorter age is normal, and it would change every minute.
    private static readonly TimeSpan SmallestShownAge = TimeSpan.FromMinutes(10);

    /// <summary>The level with its age, such as "about 46%, read 2 h ago", or that it is not known.</summary>
    public static string Describe(VehicleStatus status, DateTimeOffset now)
    {
        if (status.Level is not { } level)
        {
            return "level not known";
        }

        var age = GetAge(status.MeasuredAt, now);
        return $"{DescribeLevel(level, status.IsEstimated)}{(age is null ? null : $", read {age} ago")}";
    }

    /// <summary>The level with everything that it is based on, such as "Level now: about 46% (read 2 h ago, 3.1 kWh charged since)".</summary>
    public static string DescribeFully(VehicleStatus status, DateTimeOffset now)
    {
        if (status.Level is not { } level)
        {
            return $"Level now: not known. {DescribeUnknown(status)}";
        }

        var details = new[]
        {
            GetAge(status.MeasuredAt, now) is { } age ? $"read {age} ago" : null,
            status.ChargedEnergy >= EnergyFormat.SmallestEnergy ? $"{EnergyFormat.Energy(status.ChargedEnergy)} charged since" : null
        }.OfType<string>().ToArray();
        return $"Level now: {DescribeLevel(level, status.IsEstimated)}{(details.Length > 0 ? $" ({string.Join(", ", details)})" : null)}";
    }

    /// <summary>The last level that a car has reported, when nothing is known about what it did since.</summary>
    public static string DescribeReading((decimal Level, DateTimeOffset MeasuredAt)? reading, DateTimeOffset now)
    {
        if (reading is not { } value)
        {
            return "This car has not reported its level yet";
        }

        return GetAge(value.MeasuredAt, now) is { } age
            ? $"Last level: {EnergyFormat.Percent(value.Level)}, read {age} ago"
            : $"Level now: {EnergyFormat.Percent(value.Level)}";
    }

    /// <summary>Why the level of a car is not known, or null when it is.</summary>
    public static string? DescribeUnknown(VehicleStatus status) => status.UnknownReason switch
    {
        VehicleLevelUnknownReason.NoReading => "The car has not reported it yet.",
        VehicleLevelUnknownReason.UnpluggedSinceReading => "The car has not reported it since its last drive.",
        VehicleLevelUnknownReason.TooMuchEnergy => "More was charged than fits into its battery. Check the size of the battery in the settings.",
        VehicleLevelUnknownReason.OtherCar => "The level of this car does not rise, so another car seems to be plugged in.",
        VehicleLevelUnknownReason.NotPluggedIn => "This car says that it is not plugged in, so another car seems to be here.",
        _ => null
    };

    private static string DescribeLevel(decimal level, bool isEstimated) => $"{(isEstimated ? "about " : null)}{EnergyFormat.Percent(level)}";

    // Without minutes after an hour, because nobody needs them and they change all the time.
    private static string? GetAge(DateTimeOffset? measuredAt, DateTimeOffset now)
    {
        if (now - measuredAt is not { } age || age < SmallestShownAge)
        {
            return null;
        }

        return EnergyFormat.Duration(age < TimeSpan.FromHours(1) ? age : TimeSpan.FromHours(Math.Floor(age.TotalHours)));
    }
}
