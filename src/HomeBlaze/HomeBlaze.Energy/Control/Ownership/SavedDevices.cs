using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Control.Notices;
using HomeBlaze.Energy.Control.Saving;
using HomeBlaze.Energy.Control.Setup;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Control.Ownership;

/// <summary>
/// What a manager knows from the saved data about devices that it does not control now.
/// </summary>
/// <param name="manager">The manager.</param>
internal sealed class SavedDevices(EnergyManager manager)
{
    private readonly DeviceFinder _finder = new(manager);
    private readonly HandBackRule _rule = new(manager);

    /// <summary>
    /// Finds the devices that this manager has to give back but that cannot be found: the load is gone, or it has another device now.
    /// </summary>
    public IEnumerable<ControlNotice> FindMissingDevices(ControlStore store) => FindMissing(store)
        .Where(saved => saved.LoadName is null || !manager.Loads.TryGetValue(saved.LoadName, out var settings) || IsReplaced(saved, settings))
        .Select(saved =>
        {
            var place = saved.DevicePath.Length > 0 ? saved.DevicePath : saved.Key;
            return new ControlNotice(ControlNoticeKind.Warning, ControlTexts.DeviceMissing(saved.SerialNumber, place), place) { DeviceKey = saved.Key };
        });

    /// <summary>
    /// Whether the device of a load stays off although its manager does not exist anymore, because this one can be the same with another name.
    /// </summary>
    public bool IsKeptOffByFormerManager(ControlStore store, FlexibleLoadAdapter settings)
    {
        if (settings.Mode != FlexibleLoadMode.Off || manager.Mode == EnergyManagerMode.Simulation)
        {
            return false;
        }

        return ControlSetupBuilder.FindDevicePath(manager, settings) is { } path
            && store.FindLoad(_finder.GetKey(store, path)) is { IsKeptOff: true } saved && _rule.IsManagerGone(saved);
    }

    /// <summary>
    /// Gets the other known chargers for one of them.
    /// </summary>
    /// <param name="store">The saved data.</param>
    /// <param name="key">The key of the charger that asks.</param>
    public KnownChargers GetOthers(ControlStore store, string key) => new(_finder, store, key);

    /// <summary>
    /// Tells the owner why a charger is left alone: another one was at its place before, or it is new while another one is missing.
    /// </summary>
    /// <param name="store">The saved data.</param>
    /// <param name="load">The charger.</param>
    /// <param name="until">When it is controlled.</param>
    public ControlNotice DescribeWaiting(ControlStore store, ManagedLoad load, DateTimeOffset until)
    {
        var missing = GetOthers(store, load.Key).FindMissing().ToArray();
        var isOther = Array.Exists(missing, charger => DeviceIdentity.IsSamePath(charger.DevicePath, load.DevicePath));
        return new ControlNotice(
            ControlNoticeKind.Information,
            isOther ? ControlTexts.OtherDevice(until, manager.TimeProvider) : ControlTexts.NewDevice(missing.FirstOrDefault()?.SerialNumber, until, manager.TimeProvider));
    }

    /// <summary>
    /// Creates what is known about the device of a load without saved data.
    /// </summary>
    /// <remarks>
    /// Without a serial number, a device that was renamed is not found. When its load has another device now, it is most likely the same one, so it is
    /// switched on, and its limit is left alone. One whose number cannot be read is left alone until it can.
    /// </remarks>
    public SavedLoad Create(ControlStore store, ControlLoadSetup load, string key, string? managerPath)
    {
        var (kind, serialNumber, _) = DeviceIdentity.ParseKey(key);
        var wasRenamed = !_finder.HasUnreadableNumber(load.DevicePath) && store.Loads
            .Where(saved => (saved.ManagerPath, saved.LoadName) == (managerPath, load.Name) && (saved.SerialNumber is null || serialNumber is null))
            .Any(saved => _finder.FindPath(saved) is null);
        var created = wasRenamed ? SavedLoad.CreateUnreadable(key) : new SavedLoad { DevicePath = load.DevicePath };
        return created with
        {
            DevicePath = load.DevicePath,
            DeviceKind = kind ?? (load.Settings.FindDevice() is { } device ? DeviceIdentity.GetKind(device) : null),
            SerialNumber = serialNumber
        };
    }

    // Otherwise the load itself says that its device cannot be found.
    private bool IsReplaced(SavedLoad saved, FlexibleLoadAdapter? settings) =>
        saved.SerialNumber is not null && _rule.IsSteeredByManager(saved) && settings?.FindDevice() is not null;

    private IEnumerable<SavedLoad> FindMissing(ControlStore store) =>
        store.Loads.Where(saved => (_rule.IsSteeredByManager(saved) || _rule.IsManagerGone(saved)) && _finder.FindPath(saved) is null);
}
