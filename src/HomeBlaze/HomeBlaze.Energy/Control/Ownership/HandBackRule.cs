using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Control.Saving;
using HomeBlaze.Energy.Control.Setup;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Energy.Control.Ownership;

/// <summary>
/// Decides who gives a device back that no manager controls now, and when.
/// </summary>
/// <remarks>
/// The manager that has steered a device does it at once, whatever its mode is. As long as it exists, no other one touches the device: it may only be
/// off, and it alone knows whether the owner wants the device to stay off. Without it, any other manager does it, because nobody else would.
/// </remarks>
/// <param name="manager">The manager.</param>
internal sealed class HandBackRule(EnergyManager manager)
{
    // Time for the manager that steered a device to be loaded or to come back, before another one gives the device back.
    private static readonly TimeSpan AdoptionTime = TimeSpan.FromMinutes(5);

    private readonly DeviceFinder _finder = new(manager);

    /// <summary>
    /// Whether the manager has steered the device last.
    /// </summary>
    public bool IsSteeredByManager(SavedLoad saved) =>
        DeviceIdentity.IsSamePath(saved.ManagerPath, GetManagerPath());

    /// <summary>
    /// Whether the manager that has steered the device last does not exist now, or is not known.
    /// </summary>
    public bool IsManagerGone(SavedLoad saved) =>
        saved.ManagerPath is null || manager.PathResolver.ResolveSubject(saved.ManagerPath, PathStyle.Canonical) is not EnergyManager;

    /// <summary>
    /// Decides what the manager does with a device.
    /// </summary>
    /// <param name="saved">What is saved about the device.</param>
    /// <param name="registry">Which manager owns which device.</param>
    /// <param name="isOwned">Whether this manager owns the device already, so that it only goes on.</param>
    public HandBackDecision Decide(SavedLoad saved, ManagerRegistry registry, bool isOwned)
    {
        if (IsSteeredByManager(saved))
        {
            return StaysOff(saved) ? HandBackDecision.KeepOff : HandBackDecision.GiveBack;
        }

        // One that comes back knows better.
        var isGone = IsManagerGone(saved);
        var abandonedTime = registry.GetAbandonedTime(saved.Key, isGone, manager.TimeProvider);
        if (!isGone || (!isOwned && abandonedTime < AdoptionTime))
        {
            return HandBackDecision.LeaveAlone;
        }

        return IsOffAtAnotherManager(saved) ? HandBackDecision.LeaveAlone : HandBackDecision.GiveBack;
    }

    /// <summary>
    /// The canonical path of the manager, or null while it is not part of the graph.
    /// </summary>
    public string? GetManagerPath() => manager.PathResolver.GetPath(manager, PathStyle.Canonical);

    private bool IsDevice(SavedLoad saved, FlexibleLoadAdapter load, string? path) => path is not null
        && (DeviceIdentity.IsSamePath(path, _finder.FindPath(saved))
            || DeviceIdentity.IsSamePath(
                saved.Key, DeviceIdentity.GetKey(DeviceIdentity.GetKind(load.FindDevice()!), DeviceIdentity.GetSerialNumber(load.FindDevice()), path)));

    private bool StaysOff(SavedLoad saved) => FindLoad(manager, saved, saved.LoadName)?.Mode == FlexibleLoadMode.Off;

    // The manager can have been renamed. Another one that only simulates can be a copy, so its mode does not count.
    private bool IsOffAtAnotherManager(SavedLoad saved) => FindManagers().Any(other =>
        other.Mode != EnergyManagerMode.Simulation && FindLoad(other, saved, loadName: null)?.Mode == FlexibleLoadMode.Off);

    private IEnumerable<EnergyManager> FindManagers() =>
        ((IInterceptorSubject)manager).Context.TryGetService<ISubjectRegistry>()?.KnownSubjects.Keys.OfType<EnergyManager>() ?? [];

    // By its name as well, because its path leads nowhere after its device was renamed.
    private FlexibleLoadAdapter? FindLoad(EnergyManager manager, SavedLoad saved, string? loadName) =>
        manager.Loads.Values.FirstOrDefault(load => load is not null && IsDevice(saved, load, ControlSetupBuilder.FindDevicePath(manager, load)))
        ?? (loadName is not null && manager.Loads.GetValueOrDefault(loadName) is { } named && named.FindDevice() is null ? named : null);
}
