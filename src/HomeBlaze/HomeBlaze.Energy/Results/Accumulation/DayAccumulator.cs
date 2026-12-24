namespace HomeBlaze.Energy.Results.Accumulation;

/// <summary>
/// The sums of a local day in every variant. All totals are sums of days.
/// </summary>
internal sealed class DayAccumulator
{
    private readonly VariantAccumulator[] _variants;

    public DayAccumulator(DateOnly date, int loadCount)
    {
        Date = date;
        _variants = [new(loadCount), new(loadCount), new(loadCount)];
        Replay = new VariantAccumulator(loadCount: 0);
    }

    private DayAccumulator(DayAccumulator other)
    {
        Date = other.Date;
        Time = other.Time;
        CoveredTime = other.CoveredTime;
        ManagerTime = other.ManagerTime.Clone();
        CoveredFrom = other.CoveredFrom;
        ImportPriceHours = other.ImportPriceHours;
        ConsumedEnergy = other.ConsumedEnergy;
        NegativeConsumption = other.NegativeConsumption;
        NegativePvEnergy = other.NegativePvEnergy;
        _variants = [.. other._variants.Select(variant => variant.Clone())];
        Replay = other.Replay.Clone();
    }

    public DateOnly Date { get; }

    /// <summary>
    /// The time of all steps, covered or not.
    /// </summary>
    public TimeSpan Time { get; private set; }

    public TimeSpan CoveredTime { get; private set; }

    /// <summary>
    /// The covered time in which this or another energy manager controlled the loads.
    /// </summary>
    public ManagerTime ManagerTime { get; } = new();

    /// <summary>
    /// The virtual house in which every car charges as it really did, without its loads.
    /// </summary>
    public VariantAccumulator Replay { get; }

    /// <summary>
    /// Start of the first covered step, null without one.
    /// </summary>
    public DateTimeOffset? CoveredFrom { get; private set; }

    /// <summary>
    /// The sum of the import prices per kWh over the covered time, each times its hours.
    /// </summary>
    public decimal ImportPriceHours { get; private set; }

    /// <summary>
    /// The recorded energy in Wh of the base load and the cars.
    /// </summary>
    public decimal ConsumedEnergy { get; private set; }

    /// <summary>
    /// Energy in Wh by which the base load was below 0.
    /// </summary>
    public decimal NegativeConsumption { get; private set; }

    /// <summary>
    /// Energy in Wh by which the PV power was below 0.
    /// </summary>
    public decimal NegativePvEnergy { get; private set; }

    public VariantAccumulator this[SimulationVariant variant] => _variants[(int)variant];

    public DayAccumulator Clone() => new(this);

    /// <summary>
    /// Adds time that counts in no variant.
    /// </summary>
    public void AddUncoveredTime(TimeSpan duration) => Time += duration;

    /// <summary>
    /// Adds the time of a covered step, and what is recorded about it but does not belong to a variant.
    /// </summary>
    /// <param name="step">The step.</param>
    /// <param name="consumedPower">The recorded power in W of the base load and the cars.</param>
    /// <param name="negativePower">Power in W by which the PV power and the base load were below 0.</param>
    public void AddCoveredTime(in CoveredStep step, decimal consumedPower, (decimal PvPower, decimal BaseLoad) negativePower)
    {
        Time += step.Duration;
        CoveredTime += step.Duration;
        CoveredFrom ??= step.Start;
        ImportPriceHours += step.Price.Import * step.Duration.Ticks / TimeSpan.TicksPerHour;
        ConsumedEnergy += consumedPower * step.Duration.Ticks / TimeSpan.TicksPerHour;
        NegativeConsumption += negativePower.BaseLoad * step.Duration.Ticks / TimeSpan.TicksPerHour;
        NegativePvEnergy += negativePower.PvPower * step.Duration.Ticks / TimeSpan.TicksPerHour;
    }
}
