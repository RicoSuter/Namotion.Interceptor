namespace HomeBlaze.Samples.Charging;

/// <summary>
/// When a car is at home every day.
/// </summary>
/// <param name="ArrivalTime">The local time at which the car arrives.</param>
/// <param name="DepartureTime">The local time at which the car leaves, on the next day when it is not after the arrival.</param>
/// <param name="DaysBetweenEarlyDepartures">Once in this many days the car already leaves 4 hours after its arrival, or 0 for never.</param>
internal sealed record CarSchedule(TimeOnly ArrivalTime, TimeOnly DepartureTime, int DaysBetweenEarlyDepartures)
{
    private static readonly TimeSpan EarlyStay = TimeSpan.FromHours(4);

    /// <summary>
    /// Whether the car is at home.
    /// </summary>
    public bool IsHome(DateTime localTime) => IsHomeSince(localTime.Date, localTime) || IsHomeSince(localTime.Date.AddDays(-1), localTime);

    private bool IsHomeSince(DateTime day, DateTime localTime)
    {
        var arrival = day + ArrivalTime.ToTimeSpan();
        var departure = day + DepartureTime.ToTimeSpan();
        if (departure <= arrival)
        {
            departure = departure.AddDays(1);
        }

        if (LeavesEarly(day) && arrival + EarlyStay < departure)
        {
            departure = arrival + EarlyStay;
        }

        return localTime >= arrival && localTime < departure;
    }

    private bool LeavesEarly(DateTime day) =>
        DaysBetweenEarlyDepartures > 0
        && DateOnly.FromDateTime(day).DayNumber % DaysBetweenEarlyDepartures == DaysBetweenEarlyDepartures / 2;
}
