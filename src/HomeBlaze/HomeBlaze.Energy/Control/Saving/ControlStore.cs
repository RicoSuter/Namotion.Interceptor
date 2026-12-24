using HomeBlaze.Energy.Loads;
using HomeBlaze.Services;

namespace HomeBlaze.Energy.Control.Saving;

/// <summary>
/// What energy managers have saved about the devices that they control, in the folder <c>EnergyControl</c> of the data
/// directory. It belongs to the devices and not to a manager, so that any manager can give back a device whose manager is gone. Thread-safe.
/// </summary>
/// <remarks>
/// What must be undone has files of its own, which only exist as long as there is something. So a damaged one proves that the device was steered.
/// </remarks>
internal sealed class ControlStore
{
    private const string DirectoryName = "EnergyControl";

    private readonly DeviceFiles<SavedLoad> _loads;
    private readonly DeviceFiles<SavedCharger> _chargers;

    /// <summary>
    /// Reads what is saved.
    /// </summary>
    /// <param name="dataDirectory">The data directory.</param>
    /// <param name="writeFile">Replaces a file as a whole, null for <see cref="AtomicFile"/>.</param>
    /// <exception cref="IOException">A file cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">A file cannot be read.</exception>
    public ControlStore(string dataDirectory, Action<string, byte[]>? writeFile = null)
    {
        writeFile ??= (path, content) => AtomicFile.WriteAllBytes(path, content);
        var directory = Path.Combine(dataDirectory, DirectoryName);
        _loads = new DeviceFiles<SavedLoad>(Path.Combine(directory, "Devices"), ControlJsonContext.Default.SavedLoad, writeFile, SavedLoad.CreateUnreadable);
        _chargers = new DeviceFiles<SavedCharger>(Path.Combine(directory, "Chargers"), ControlJsonContext.Default.SavedCharger, writeFile, _ => null);
    }

    /// <summary>
    /// The devices with something that must be undone.
    /// </summary>
    public ICollection<SavedLoad> Loads => _loads.Records;

    /// <summary>
    /// The chargers that were controlled at any time.
    /// </summary>
    public ICollection<SavedCharger> Chargers => _chargers.Records;

    /// <summary>
    /// Finds what is saved about a device, or null without anything.
    /// </summary>
    public SavedLoad? FindLoad(string key) => _loads.Find(key);

    /// <summary>
    /// Finds what is saved about a charger and its car, or null without anything.
    /// </summary>
    public SavedCharger? FindCharger(string key) => _chargers.Find(key);

    /// <summary>
    /// Saves a device, or deletes it when nothing must be undone.
    /// </summary>
    /// <exception cref="IOException">The file cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The file cannot be written.</exception>
    public void Save(SavedLoad load)
    {
        if (load.HasChanges)
        {
            _loads.Save(load);
        }
        else
        {
            _loads.Delete(load.Key);
        }
    }

    /// <summary>
    /// Saves a charger and its car.
    /// </summary>
    /// <exception cref="IOException">The file cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The file cannot be written.</exception>
    public void Save(SavedCharger charger) => _chargers.Save(charger);

    /// <summary>
    /// Deletes what must be undone at a device.
    /// </summary>
    /// <exception cref="IOException">The file cannot be deleted.</exception>
    /// <exception cref="UnauthorizedAccessException">The file cannot be deleted.</exception>
    public void Delete(string key) => _loads.Delete(key);

    /// <summary>
    /// Deletes what is known about a charger.
    /// </summary>
    /// <exception cref="IOException">The file cannot be deleted.</exception>
    /// <exception cref="UnauthorizedAccessException">The file cannot be deleted.</exception>
    public void DeleteCharger(string key) => _chargers.Delete(key);

    /// <summary>
    /// Continues with the serial number of a device that was only known by its path before. What was already saved with the number stays.
    /// </summary>
    /// <param name="devicePath">The canonical path of the device.</param>
    /// <param name="kind">The kind of the device.</param>
    /// <param name="key">Its key with the serial number.</param>
    /// <exception cref="IOException">A file cannot be written or deleted.</exception>
    /// <exception cref="UnauthorizedAccessException">A file cannot be written or deleted.</exception>
    public void AddSerialNumber(string devicePath, string kind, string key)
    {
        _loads.AddSerialNumber(devicePath, kind, key, (known, later) => known.Add(later));
        _chargers.AddSerialNumber(devicePath, kind, key, (known, _) => known);
    }
}
