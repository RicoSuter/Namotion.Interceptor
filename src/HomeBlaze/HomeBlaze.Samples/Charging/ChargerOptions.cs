namespace HomeBlaze.Samples.Charging;

/// <summary>
/// The properties of a simulated charger and of the car that uses it.
/// </summary>
/// <param name="Name">The name of the charger in the house.</param>
/// <param name="Phases">The number of phases, 1 or 3.</param>
/// <param name="InstallationCurrent">The most the installation allows per phase in A.</param>
/// <param name="CarCapacity">The energy in Wh that fits into the car.</param>
/// <param name="DailyEnergy">The energy in Wh that the car wants when it arrives.</param>
/// <param name="Schedule">When the car is at home.</param>
/// <param name="CarReportInterval">How often the car reports its level, counted from midnight on.</param>
internal sealed record ChargerOptions(
    string Name, int Phases, int InstallationCurrent, decimal CarCapacity, decimal DailyEnergy, CarSchedule Schedule, TimeSpan CarReportInterval)
{
    private const decimal Voltage = 230m;

    // Of the energy from the charger, as usual for a car.
    private const decimal ChargingEfficiency = 0.9m;

    /// <summary>
    /// The most the charger supplies in W.
    /// </summary>
    public decimal MaximumPower => GetPower(InstallationCurrent);

    /// <summary>
    /// The power in W at a current per phase in A.
    /// </summary>
    public decimal GetPower(decimal current) => Phases * Voltage * current;

    /// <summary>
    /// The level from 0 to 1 of a car that still wants an energy in Wh from the charger.
    /// </summary>
    public decimal GetCarLevel(decimal wantedEnergy) => Math.Max(0m, 1m - wantedEnergy * ChargingEfficiency / CarCapacity);

    /// <summary>
    /// Whether the car reports between two local times of the same or of two following days.
    /// </summary>
    public bool ReportsBetween(DateTime from, DateTime to) =>
        from.Date != to.Date || from.TimeOfDay.Ticks / CarReportInterval.Ticks != to.TimeOfDay.Ticks / CarReportInterval.Ticks;
}
