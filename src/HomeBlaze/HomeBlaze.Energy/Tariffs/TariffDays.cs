namespace HomeBlaze.Energy.Tariffs;

/// <summary>
/// The day types of a tariff. A holiday counts as <see cref="SundayAndHoliday"/>, also on a Saturday.
/// </summary>
[Flags]
public enum TariffDays
{
    Weekday = 1,
    Saturday = 2,
    SundayAndHoliday = 4,
}
