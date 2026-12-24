namespace HomeBlaze.Energy.Tests.Testing.Live;

/// <summary>
/// The production of a <see cref="LiveHouse"/> in W at a time since the start.
/// </summary>
internal static class LiveSun
{
    private static readonly TimeSpan DayLength = TimeSpan.FromHours(10);

    /// <summary>A day without clouds that begins an hour after sunrise, with 10 kW at noon.</summary>
    public static decimal GetClearDay(TimeSpan time) => Math.Max(0m, 10000m * (decimal)Math.Sin(Math.PI * ((time + TimeSpan.FromHours(1)) / DayLength)));

    /// <summary>Creates 8 hours with clouds that cover up to 70 % of the sun and change about every 3 min.</summary>
    public static Func<TimeSpan, decimal> CreateRandomClouds(int seed)
    {
        var random = new Random(seed);
        var cover = 0m;
        var powers = new decimal[2 * 60 * 8];
        for (var index = 0; index < powers.Length; index++)
        {
            cover = random.Next(0, 6) == 0 ? random.Next(0, 70) / 100m : cover;
            powers[index] = 10500m * (1m - cover) + random.Next(-150, 150);
        }

        return time => powers[(int)(time.TotalSeconds / 30)];
    }
}
