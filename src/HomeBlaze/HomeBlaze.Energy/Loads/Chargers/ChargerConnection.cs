using HomeBlaze.Energy.Site.Reading.Values;

namespace HomeBlaze.Energy.Loads.Chargers;

/// <summary>
/// Finds out whether the charger of a load can be reached. Otherwise its values are the last known ones and not those of now.
/// </summary>
public static class ChargerConnection
{
    /// <summary>
    /// Whether a charger can be reached now, also behind a cloud that answers for it. Null when the load has no charger.
    /// </summary>
    /// <param name="load">The load.</param>
    /// <param name="now">The current time.</param>
    public static bool? IsReachable(FlexibleLoadAdapter? load, DateTimeOffset now)
    {
        if ((load as ChargerLoad)?.FindCharger() is not { } charger)
        {
            return null;
        }

        var reading = ChargerReading.Read(charger);
        return reading is { IsConnected: true, IsPluggedIn: not null } && now - reading.ReadAt <= LiveValue.GetLoadTimeout(((ChargerLoad)load).ReportingDelay);
    }
}
