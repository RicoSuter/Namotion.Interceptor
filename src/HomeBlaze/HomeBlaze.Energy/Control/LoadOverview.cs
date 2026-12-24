using HomeBlaze.Energy.Control.Notices;
using HomeBlaze.Energy.Control.Ownership;
using HomeBlaze.Energy.Control.Setup;
using HomeBlaze.Energy.Loads;

namespace HomeBlaze.Energy.Control;

/// <summary>
/// What the owner sees about his devices: the one of each configured load, and those without a load.
/// </summary>
/// <param name="manager">The manager.</param>
/// <param name="loads">The devices that the manager owns.</param>
internal sealed class LoadOverview(EnergyManager manager, ManagedLoads loads)
{
    private readonly DeviceFinder _finder = new(manager);
    private readonly HandBackRule _rule = new(manager);
    private readonly SavedDevices _saved = new(manager);

    /// <summary>
    /// The paths of the devices that are still given back although no load of the manager has them anymore.
    /// </summary>
    public IEnumerable<string> Removed => loads.All.Where(load => load.State == LoadControlState.GivingBack).Select(load => load.DevicePath).Except(
        manager.Loads.Values.Select(settings => settings is null ? null : ControlSetupBuilder.FindDevicePath(manager, settings)).OfType<string>(),
        DeviceIdentity.PathComparer);

    /// <summary>
    /// The devices that cannot be found, so that they are still as they were left, and that have no load anymore.
    /// </summary>
    public IEnumerable<ControlNotice> Missing => loads.FindStore(out _) is { } store ? _saved.FindMissingDevices(store) : [];

    /// <summary>
    /// Finds the device of a configured load, also one that is only given back or kept off, or null when the manager does not own it.
    /// </summary>
    /// <param name="name">The name of the load.</param>
    /// <param name="settings">The entry of the configuration.</param>
    public ManagedLoad? Find(string name, FlexibleLoadAdapter settings)
    {
        if (loads.FindStore(out _) is not { } store || loads.Identified.FindProblem(name) is not null)
        {
            return null;
        }

        // By name while the path leads nowhere, because the device was renamed.
        var key = ControlSetupBuilder.FindDevicePath(manager, settings) is { } path ? _finder.GetKey(store, path) : null;
        return loads.All.FirstOrDefault(load => key is null
            ? load.Setup is null && load.Controller.Saved.LoadName == name && _rule.IsSteeredByManager(load.Controller.Saved)
            : DeviceIdentity.IsSamePath(load.Key, key));
    }

    /// <summary>
    /// Gets why a configured load is not controlled although its device is there, or null: another load has the same device.
    /// </summary>
    public ControlNotice? FindProblem(string name) => loads.Identified.FindProblem(name);

    /// <summary>
    /// Tells the owner until when and why a charger is left alone, or null.
    /// </summary>
    public ControlNotice? FindWaiting(ManagedLoad load) => load is { Setup: not null, Session.WaitingUntil: { } until } && loads.FindStore(out _) is { } store
        ? _saved.DescribeWaiting(store, load, until)
        : null;

    /// <summary>
    /// Whether the device of a load stays off although the manager that has steered it does not exist anymore.
    /// </summary>
    public bool IsKeptOffByFormerManager(FlexibleLoadAdapter settings) =>
        loads.FindStore(out _) is { } store && _saved.IsKeptOffByFormerManager(store, settings);
}
