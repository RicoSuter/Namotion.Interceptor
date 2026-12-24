using Namotion.Devices.Shelly.Bluetooth.BTHome;

namespace Namotion.Devices.Shelly.Bluetooth;

/// <summary>
/// The Bluetooth devices that a Shelly device relayed in the last <see cref="MaximumAge"/>, at most
/// <see cref="MaximumCount"/>, the oldest evicted first. Safe to use from several threads.
/// </summary>
internal sealed class ShellyRecentBluetoothDevices
{
    internal static readonly TimeSpan MaximumAge = TimeSpan.FromMinutes(10);

    internal const int MaximumCount = 32;

    private readonly Lock _lock = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    /// <summary>Records a broadcast and drops the entries older than <see cref="MaximumAge"/> and beyond <see cref="MaximumCount"/>.</summary>
    public void Record(ShellyBluetoothAdvertisement advertisement)
    {
        var serviceData = advertisement.ServiceData.Span;
        var isEncrypted = BTHomeParser.IsEncrypted(serviceData);

        lock (_lock)
        {
            if (!_entries.TryGetValue(advertisement.MacAddress, out var entry))
            {
                entry = new Entry();
                _entries.Add(advertisement.MacAddress, entry);
            }

            entry.Name = advertisement.Name ?? entry.Name;
            entry.SignalStrength = advertisement.SignalStrength;
            entry.IsEncrypted = isEncrypted;
            entry.HasButton = entry.HasButton || BTHomeParser.ContainsButtonObject(serviceData);
            entry.LastHeard = advertisement.ReceivedAt;

            Prune(advertisement.ReceivedAt);
        }
    }

    /// <summary>Gets the devices heard within <see cref="MaximumAge"/> before <paramref name="now"/>.</summary>
    public IReadOnlyList<ShellyRecentBluetoothDevice> GetSnapshot(DateTimeOffset now)
    {
        lock (_lock)
        {
            var devices = new List<ShellyRecentBluetoothDevice>(_entries.Count);
            foreach (var (macAddress, entry) in _entries)
            {
                if (now - entry.LastHeard <= MaximumAge)
                    devices.Add(new ShellyRecentBluetoothDevice(macAddress, entry.Name, entry.SignalStrength, entry.IsEncrypted, entry.HasButton, entry.LastHeard));
            }

            return devices;
        }
    }

    // Called under _lock.
    private void Prune(DateTimeOffset now)
    {
        List<string>? expired = null;
        foreach (var (macAddress, entry) in _entries)
        {
            if (now - entry.LastHeard > MaximumAge)
                (expired ??= []).Add(macAddress);
        }

        if (expired != null)
        {
            foreach (var macAddress in expired)
                _entries.Remove(macAddress);
        }

        while (_entries.Count > MaximumCount)
        {
            string? oldest = null;
            var oldestLastHeard = DateTimeOffset.MaxValue;
            foreach (var (macAddress, entry) in _entries)
            {
                if (entry.LastHeard < oldestLastHeard)
                {
                    oldest = macAddress;
                    oldestLastHeard = entry.LastHeard;
                }
            }

            _entries.Remove(oldest!);
        }
    }

    private sealed class Entry
    {
        public string? Name { get; set; }

        public int SignalStrength { get; set; }

        public bool IsEncrypted { get; set; }

        public bool HasButton { get; set; }

        public DateTimeOffset LastHeard { get; set; }
    }
}
