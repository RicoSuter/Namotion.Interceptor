using HomeBlaze.Energy.Control.Notices;
using HomeBlaze.Energy.Control.Ownership;
using HomeBlaze.Energy.Control.Saving;
using HomeBlaze.Energy.Loads;

namespace HomeBlaze.Energy.Control.Setup;

/// <summary>
/// The configured loads by the keys of their devices. Several entries of the graph can be the same device, and only one load controls it.
/// </summary>
internal sealed class IdentifiedLoads
{
    private readonly Dictionary<string, ControlLoadSetup> _loads = new(DeviceIdentity.PathComparer);
    private readonly Dictionary<string, ControlNotice> _problems = new(StringComparer.Ordinal);

    private IdentifiedLoads()
    {
    }

    /// <summary>
    /// No loads.
    /// </summary>
    public static IdentifiedLoads Empty { get; } = new();

    /// <summary>
    /// The load of each device.
    /// </summary>
    public IReadOnlyDictionary<string, ControlLoadSetup> Loads => _loads;

    /// <summary>
    /// Finds the devices of loads. What is saved by path continues under the serial number once the device has reported it.
    /// </summary>
    /// <param name="loads">The loads.</param>
    /// <param name="store">What is saved about the devices.</param>
    /// <param name="finder">Finds the devices.</param>
    /// <param name="isCalling">Whether a call runs for a key, so that its saved data must not change its name now.</param>
    /// <exception cref="IOException">A file cannot be written or deleted.</exception>
    /// <exception cref="UnauthorizedAccessException">A file cannot be written or deleted.</exception>
    public static IdentifiedLoads Create(
        IEnumerable<ControlLoadSetup> loads, ControlStore store, DeviceFinder finder, Func<string, bool> isCalling)
    {
        var identified = new IdentifiedLoads();
        foreach (var same in loads.GroupBy(load => isCalling(load.DevicePath) ? load.DevicePath : GetKey(load, store, finder), DeviceIdentity.PathComparer))
        {
            // The one at its last known place, because a mistyped number can be the one of another device.
            var path = store.FindCharger(same.Key)?.DevicePath ?? store.FindLoad(same.Key)?.DevicePath;
            var chosen = same.FirstOrDefault(load => DeviceIdentity.IsSamePath(load.DevicePath, path)) ?? same.First();
            identified._loads[same.Key] = chosen;
            foreach (var other in same.Where(load => load != chosen))
            {
                identified._problems[other.Name] = new ControlNotice(ControlNoticeKind.Information, ControlTexts.SameDevice(chosen.Name), same.Key);
            }
        }

        return identified;
    }

    /// <summary>
    /// Gets why a load does not control its device, because another one has the same, or null.
    /// </summary>
    public ControlNotice? FindProblem(string name) => _problems.GetValueOrDefault(name);

    private static string GetKey(ControlLoadSetup load, ControlStore store, DeviceFinder finder)
    {
        var key = finder.GetKey(store, load.DevicePath);
        if (load.Settings.FindDevice() is { } device && DeviceIdentity.GetSerialNumber(device) is not null)
        {
            store.AddSerialNumber(load.DevicePath, DeviceIdentity.GetKind(device), key);
        }

        return key;
    }
}
