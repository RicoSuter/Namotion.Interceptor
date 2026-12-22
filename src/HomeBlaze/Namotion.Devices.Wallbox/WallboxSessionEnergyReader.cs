using Namotion.Devices.Wallbox.Model;

namespace Namotion.Devices.Wallbox;

/// <summary>
/// Reads the energy of all charging sessions of a charger. Not thread-safe: one call at a time.
/// </summary>
internal sealed class WallboxSessionEnergyReader
{
    private const int FirstYear = 2019;

    // Completed years are read once per charger and configuration; the current year again every 30 minutes. Values in Wh.
    private readonly Dictionary<int, decimal> _yearlyEnergy = new();
    private DateTimeOffset _lastRead = DateTimeOffset.MinValue;
    private string? _serialNumber;

    /// <summary>
    /// Gets the energy of all sessions of the charger, or <c>null</c> when they were read less than 30 minutes ago. Throws when a request
    /// fails or the read is canceled.
    /// </summary>
    public async Task<decimal?> ReadAsync(
        WallboxClient client, string serialNumber, ChargerConfiguration configuration, CancellationToken cancellationToken)
    {
        if (_serialNumber != serialNumber)
        {
            Reset();
            _serialNumber = serialNumber;
        }

        var now = DateTimeOffset.UtcNow;
        if (now <= _lastRead.AddMinutes(30))
        {
            return null;
        }

        for (var year = now.Year; year >= FirstYear; year--)
        {
            if (year != now.Year && _yearlyEnergy.ContainsKey(year))
            {
                continue;
            }

            var yearStart = new DateTimeOffset(year, 1, 1, 0, 0, 0, TimeSpan.Zero);
            var sessions = await client.GetChargingSessionsAsync(
                configuration.GroupId, configuration.ChargerId, yearStart, year == now.Year ? now : yearStart.AddYears(1), cancellationToken);
            _yearlyEnergy[year] = sessions.Sum(session => session.Attributes?.Energy ?? 0);
        }

        // A request can return without observing the cancellation.
        cancellationToken.ThrowIfCancellationRequested();

        _lastRead = DateTimeOffset.UtcNow;
        return _yearlyEnergy.Values.Sum();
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
