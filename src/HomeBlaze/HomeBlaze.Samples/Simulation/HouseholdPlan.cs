namespace HomeBlaze.Samples.Simulation;

/// <summary>
/// What the simulated house needs without its cars: standby, a fridge, light, cooking and some appliances.
/// </summary>
internal sealed class HouseholdPlan
{
    private readonly int[] _power = new int[RepeatingDays.Count * RepeatingDays.MinutesPerDay];

    /// <param name="seed">The same seed gives the same days.</param>
    /// <param name="persons">The number of persons who live in the house.</param>
    public HouseholdPlan(int seed, int persons)
    {
        Seed = seed;
        Persons = persons;

        var random = new Random(seed);
        for (var day = 0; day < RepeatingDays.Count; day++)
        {
            AddDay(random, _power.AsSpan(day * RepeatingDays.MinutesPerDay, RepeatingDays.MinutesPerDay), persons);
        }
    }

    /// <summary>The seed of the days.</summary>
    public int Seed { get; }

    /// <summary>The number of persons who live in the house.</summary>
    public int Persons { get; }

    /// <summary>
    /// Gets the power in W.
    /// </summary>
    public decimal GetPower(DateTime localTime) => _power[RepeatingDays.GetMinute(localTime)];

    private static void AddDay(Random random, Span<int> minutes, int persons)
    {
        minutes.Fill(120 + 25 * persons);
        for (var start = random.Next(60); start < minutes.Length; start += 60)
        {
            Add(minutes, start, 20, 80);
        }

        if (persons == 0)
        {
            return;
        }

        // Breakfast, light and screens in the evening, dinner, sometimes lunch.
        Add(minutes, random.Next(6 * 60 + 15, 7 * 60 + 15), 35, 900);
        Add(minutes, random.Next(17 * 60 + 30, 18 * 60 + 30), 270, 130 + 45 * persons);
        Add(minutes, random.Next(18 * 60, 19 * 60), 40, 1900);
        if (random.NextDouble() < 0.5)
        {
            Add(minutes, random.Next(11 * 60 + 30, 12 * 60 + 30), 30, 1700);
        }

        for (var person = 0; person < persons; person++)
        {
            if (random.NextDouble() < 0.4)
            {
                Add(minutes, random.Next(9 * 60, 21 * 60), 50, 1600);
            }
        }
    }

    private static void Add(Span<int> minutes, int start, int duration, int power)
    {
        foreach (ref var minute in minutes.Slice(start, Math.Min(duration, minutes.Length - start)))
        {
            minute += power;
        }
    }
}
