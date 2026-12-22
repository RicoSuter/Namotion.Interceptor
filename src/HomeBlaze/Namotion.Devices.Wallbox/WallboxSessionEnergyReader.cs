using Namotion.Devices.Wallbox.Model;

namespace Namotion.Devices.Wallbox;

/// <summary>
/// Reads the energy of all charging sessions of a charger. Not thread-safe: one call at a time.
/// </summary>
internal sealed class WallboxSessionEnergyReader(TimeProvider timeProvider)
{
    private const int FirstYear = 2019;

    // A complete year is not read again, per charger and configuration, and the others are read again at every read. Values in Wh.
    private readonly Dictionary<int, (decimal Energy, bool IsComplete)> _yearlyEnergy = new();
    private DateTimeOffset _lastRead = DateTimeOffset.MinValue;
    private string? _serialNumber;

    /// <summary>
    /// Gets the energy of all finished sessions of the charger, or <c>null</c> when they were read less than 30 minutes ago. Throws when a
    /// request fails or the read is canceled. <paramref name="hasRunningSession"/> tells whether the status of the poll shows a session whose energy the
    /// charger adds to the total itself.
    /// </summary>
    public async Task<decimal?> ReadAsync(
        WallboxClient client, string serialNumber, ChargerConfiguration configuration, bool hasRunningSession, CancellationToken cancellationToken)
    {
        if (_serialNumber != serialNumber)
        {
            Reset();
            _serialNumber = serialNumber;
        }

        var now = timeProvider.GetUtcNow();
        if (now <= _lastRead.AddMinutes(30))
        {
            return null;
        }

        for (var year = now.Year; year >= FirstYear; year--)
        {
            if (_yearlyEnergy.TryGetValue(year, out var stored) && stored.IsComplete)
            {
                continue;
            }

            // A year read before it ended lacks the sessions that started after the read, so it is read once more over its whole range. The
            // cloud lists a session only once it finished, so the former year also lacks a running session that started before midnight,
            // until a read at which no session runs.
            var yearStart = new DateTimeOffset(year, 1, 1, 0, 0, 0, TimeSpan.Zero);
            var yearEnd = yearStart.AddYears(1);
            var hasEnded = now >= yearEnd;
            var isComplete = hasEnded && !(hasRunningSession && year == now.Year - 1);
            var sessions = await client.GetChargingSessionsAsync(
                configuration.GroupId, configuration.ChargerId, yearStart, hasEnded ? yearEnd : now, cancellationToken);
            _yearlyEnergy[year] = (sessions.Sum(session => session.Attributes?.Energy ?? 0), isComplete);
        }

        // A request can return without observing the cancellation.
        cancellationToken.ThrowIfCancellationRequested();

        _lastRead = timeProvider.GetUtcNow();
        return _yearlyEnergy.Values.Sum(year => year.Energy);
    }

    /// <summary>
    /// Forgets the energy read so far, so that the next read requests every year again.
    /// </summary>
    public void Reset()
    {
        _serialNumber = null;
        _lastRead = DateTimeOffset.MinValue;
        _yearlyEnergy.Clear();
    }
}
