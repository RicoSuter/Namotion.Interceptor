namespace HomeBlaze.Samples.Simulation;

/// <summary>
/// The sun of the simulated days. It is always spring, so that the house has enough sun at any time of the year.
/// </summary>
internal sealed class WeatherPlan
{
    private const double SunriseHour = 6.5;
    private const double SunsetHour = 19.5;

    // Modules lose some of their peak power to heat and the inverter, also under a clear sky.
    private const double ClearSkyShare = 0.85;

    private readonly double[] _clearness = new double[RepeatingDays.Count * RepeatingDays.MinutesPerDay];

    /// <param name="seed">The same seed gives the same days.</param>
    /// <param name="cloudiness">How cloudy the days are, from 0 for a clear sky to 1.</param>
    public WeatherPlan(int seed, decimal cloudiness)
    {
        Seed = seed;
        Cloudiness = cloudiness;

        Array.Fill(_clearness, 1d);
        var random = new Random(seed);
        for (var day = 0; day < RepeatingDays.Count; day++)
        {
            var minutes = _clearness.AsSpan(day * RepeatingDays.MinutesPerDay, RepeatingDays.MinutesPerDay);
            var kind = random.NextDouble();
            if (kind < (double)cloudiness / 4)
            {
                // Covered all day, a bit brighter every now and then.
                minutes.Fill(0.15 + 0.1 * random.NextDouble());
                AddClouds(random, minutes, count: 6, minimum: 0.25, maximum: 0.4);
            }
            else
            {
                // A day on which sun and clouds alternate, or a fair one.
                var count = kind < (double)cloudiness ? random.Next(25, 45) : (int)((double)cloudiness * random.Next(5, 25));
                AddClouds(random, minutes, count, minimum: 0.2, maximum: 0.6);
            }
        }
    }

    /// <summary>The seed of the days.</summary>
    public int Seed { get; }

    /// <summary>How cloudy the days are.</summary>
    public decimal Cloudiness { get; }

    /// <summary>
    /// Gets the share from 0 to 1 of the peak power that the PV produces, the same for a whole minute.
    /// </summary>
    public double GetSunlight(DateTime localTime)
    {
        var position = (localTime.Hour + localTime.Minute / 60d - SunriseHour) / (SunsetHour - SunriseHour);
        return position is <= 0 or >= 1
            ? 0
            : ClearSkyShare * Math.Pow(Math.Sin(Math.PI * position), 1.25) * _clearness[RepeatingDays.GetMinute(localTime)];
    }

    private static void AddClouds(Random random, Span<double> minutes, int count, double minimum, double maximum)
    {
        for (var index = 0; index < count; index++)
        {
            var start = random.Next((int)(SunriseHour * 60), (int)(SunsetHour * 60));
            var duration = random.Next(4, 46);
            minutes.Slice(start, duration).Fill(minimum + (maximum - minimum) * random.NextDouble());
        }
    }
}
