using System.Collections.Immutable;
using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Control.Ownership;
using HomeBlaze.Energy.Control.Saving;
using HomeBlaze.Energy.Control.Sessions;
using HomeBlaze.Energy.Control.Setup;
using HomeBlaze.Energy.Control.Steering;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using Microsoft.Extensions.Logging;

namespace HomeBlaze.Energy.Control;

/// <summary>
/// The devices that one manager owns: the configured ones while it controls them, and all that it still has to give back.
/// </summary>
/// <param name="manager">The manager.</param>
/// <param name="registry">Which manager owns which device.</param>
/// <param name="dataDirectory">Where the state is saved, or null without a data directory.</param>
/// <param name="logger">The logger of the manager.</param>
/// <param name="report">Takes what has happened.</param>
internal sealed class ManagedLoads(
    EnergyManager manager, ManagerRegistry registry, string? dataDirectory, ILogger logger, Action<ControlEvent> report)
{
    private readonly ControlOwner _owner = new(manager.GetTitle);
    private readonly HandBackRule _rule = new(manager);
    private readonly DeviceFinder _finder = new(manager);
    private readonly SavedDevices _saved = new(manager);
    private readonly Dictionary<string, ManagedLoad> _loads = new(DeviceIdentity.PathComparer);

    // Since the start, so that a charger that is back at its place is known from one that was never away.
    private readonly HashSet<string> _followedKeys = new(DeviceIdentity.PathComparer);
    private readonly HashSet<string> _unreadableKeys = new(DeviceIdentity.PathComparer);
    private ImmutableArray<string> _meters = [];

    /// <summary>
    /// All devices that the manager owns.
    /// </summary>
    public IReadOnlyCollection<ManagedLoad> All => _loads.Values;

    /// <summary>
    /// The devices that the manager controls.
    /// </summary>
    public IEnumerable<ManagedLoad> Configured => _loads.Values.Where(load => load.Setup is not null);

    /// <summary>
    /// The loads of the last configuration by device, none while nothing is controlled.
    /// </summary>
    public IdentifiedLoads Identified { get; private set; } = IdentifiedLoads.Empty;

    /// <summary>
    /// Whether the manager owns no device and no device in the saved files needs one.
    /// </summary>
    public bool IsEmpty => _loads.Count == 0 && (dataDirectory is null || FindStore(out _) is { Loads.Count: 0 });

    /// <summary>
    /// Takes over the devices of the configuration, and starts to give back all others.
    /// </summary>
    /// <param name="setup">The configuration.</param>
    /// <returns>A device or meter that another manager owns, or null. Nothing is controlled in that case.</returns>
    /// <exception cref="IOException">There is no data directory, or it cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The saved state cannot be read.</exception>
    public ClaimConflict? TryConfigure(ControlSetup setup)
    {
        var store = registry.GetStore(
            dataDirectory ?? throw new IOException("There is no data directory. Without it, the devices could not be given back after a crash."));
        EndLoadsWithoutNumber(setup);
        var identified = IdentifiedLoads.Create(setup.Loads, store, _finder, IsCalling);
        if (registry.TryClaim(_owner, [.. setup.GetOwnedPaths(), .. identified.Loads.Keys]) is { } conflict)
        {
            // The owner knows paths and not keys.
            return identified.Loads.TryGetValue(conflict.Path, out var same) ? conflict with { Path = same.DevicePath } : conflict;
        }

        (Identified, _meters, _owner.IsControlling) = (identified, setup.GridMeters, true);
        var managerPath = _rule.GetManagerPath();
        foreach (var (key, load) in identified.Loads)
        {
            if (!_loads.TryGetValue(key, out var managed))
            {
                _loads[key] = managed = Create(store, store.FindLoad(key) ?? _saved.Create(store, load, key, managerPath));
            }

            managed.Configure(load, managerPath);
        }

        foreach (var managed in _loads.Where(entry => !identified.Loads.ContainsKey(entry.Key)).Select(entry => entry.Value))
        {
            EndControl(managed);
        }

        AdoptDevices(store);
        return null;
    }

    /// <summary>
    /// Starts to give all devices back, also those in the saved files that this manager has steered or whose manager is gone.
    /// </summary>
    /// <param name="forgetsFailures">Whether devices that have refused commands are tried again at once.</param>
    /// <returns>Why the saved files cannot be read, or null.</returns>
    public string? EndControl(bool forgetsFailures)
    {
        _meters = [];
        Identified = IdentifiedLoads.Empty;
        _owner.IsControlling = false;
        if (FindStore(out var problem) is { } store)
        {
            AdoptDevices(store);
        }

        foreach (var load in _loads.Values)
        {
            EndControl(load, forgetsFailures);
        }

        return problem;
    }

    /// <summary>
    /// Takes the results of the calls that have ended.
    /// </summary>
    public void CompleteCalls()
    {
        foreach (var load in _loads.Values)
        {
            load.Controller.CompleteCall();
        }
    }

    /// <summary>
    /// Sends what is asked of the devices.
    /// </summary>
    public void Act()
    {
        foreach (var load in _loads.Values)
        {
            try
            {
                load.Act(HandBackLoads.FindLoad(manager, load));
            }
            catch (Exception exception)
            {
                // The other devices must not wait for this one.
                logger.LogError(exception, "The energy manager {Title} could not control {Device}.", manager.Title, load.DevicePath);
            }
        }
    }

    /// <summary>
    /// Releases the devices that are not controlled anymore and get nothing from this manager. The next step takes those that it still needs again.
    /// </summary>
    public void ReleaseUnused()
    {
        foreach (var (key, load) in _loads.ToArray())
        {
            // One that stays off or is missing keeps its file, and another manager can have it.
            var hasNothingToDo = load.Controller.IsGivenBack || load.Setpoint is null || _finder.FindPath(load.Controller.Saved) is null;
            if (load.Setup is null && !load.Controller.IsCalling && hasNothingToDo)
            {
                _loads.Remove(key);
            }
        }

        registry.ReleaseExcept(_owner, new HashSet<string>(
            [.. _loads.Keys, .. _loads.Values.Select(load => load.DevicePath), .. _meters], DeviceIdentity.PathComparer));
    }

    /// <summary>
    /// Gives all devices back at the same time, without waiting until they have shown it.
    /// </summary>
    public Task GiveBackNowAsync(CancellationToken cancellationToken)
    {
        _owner.IsControlling = false;
        return Task.WhenAll(_loads.Values.Select(load => GiveBackNowAsync(load, cancellationToken)));
    }

    /// <summary>
    /// Releases everything.
    /// </summary>
    public void ReleaseAll()
    {
        _loads.Clear();
        registry.Stop(_owner);
    }

    private async Task GiveBackNowAsync(ManagedLoad load, CancellationToken cancellationToken)
    {
        try
        {
            await GiveBackAsync(load, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The energy manager {Title} could not give back {Device}. The next start does it.", manager.Title, load.DevicePath);
        }
    }

    private async Task GiveBackAsync(ManagedLoad load, CancellationToken cancellationToken)
    {
        // First, because an entry of a manager that was removed from the graph does not find its device anymore. Whether it stays off is as of the last step,
        // because such a manager can be back under another name.
        load.EndControl(load.Controller.Saved.IsKeptOff ? HandBackDecision.KeepOff : HandBackDecision.GiveBack);
        await load.Controller.GiveBackNowAsync(load.Setpoint is null ? null : HandBackLoads.FindLoad(manager, load), cancellationToken).ConfigureAwait(false);
        load.SaveGivenBack();
    }

    /// <summary>
    /// Logs that a device cannot be read, once for each device, because every step tries it again.
    /// </summary>
    public void LogUnreadable(ManagedLoad load, Exception exception)
    {
        if (_unreadableKeys.Add(load.Key))
        {
            logger.LogError(exception, "The energy manager {Title} could not read {Device}.", manager.Title, load.DevicePath);
        }
    }

    private bool IsCalling(string key) => _loads.GetValueOrDefault(key)?.Controller.IsCalling == true;

    // Its saved data gets another key now, and the load continues with it as after a restart.
    private void EndLoadsWithoutNumber(ControlSetup setup)
    {
        foreach (var load in setup.Loads.Where(load => DeviceIdentity.GetSerialNumber(load.Settings.FindDevice()) is not null && !IsCalling(load.DevicePath)))
        {
            if (_loads.Remove(load.DevicePath, out var managed))
            {
                managed.Session.Save(manager.TimeProvider.GetUtcNow());
            }
        }
    }

    // The file tells where a device was last, also when it has no load anymore.
    private void EndControl(ManagedLoad load, bool forgetsFailures = true)
    {
        var decision = _rule.Decide(load.Controller.Saved, registry, isOwned: true);
        try
        {
            load.EndControl(decision, forgetsFailures);
        }
        catch (Exception exception)
        {
            // The other devices must be given back as well, and only what is shown of its car is missing.
            LogUnreadable(load, exception);
        }

        if (_finder.FindPath(load.Controller.Saved) is { } path)
        {
            load.SetDevicePath(path);
        }
    }

    private ManagedLoad Create(ControlStore store, SavedLoad saved)
    {
        var controller = new LoadController(new DeviceMemory(store, saved), manager.TimeProvider, logger);
        var session = new ChargerSession(
            store, saved.Key, wasReplaced: !_followedKeys.Add(saved.Key), _saved.GetOthers(store, saved.Key), logger) { DevicePath = saved.DevicePath };
        return new ManagedLoad(controller, session, manager.TimeProvider, report);
    }

    /// <summary>
    /// Finds the saved data, or null when it cannot be read or there is no data directory.
    /// </summary>
    /// <param name="problem">Why it cannot be read, or null.</param>
    public ControlStore? FindStore(out string? problem)
    {
        problem = null;
        try
        {
            return dataDirectory is null ? null : registry.GetStore(dataDirectory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            problem = $"The saved state of the devices cannot be read: {exception.Message}";
            return null;
        }
    }

    private void AdoptDevices(ControlStore store)
    {
        foreach (var saved in store.Loads)
        {
            var isMine = !_loads.ContainsKey(saved.Key) && _rule.Decide(saved, registry, isOwned: false) != HandBackDecision.LeaveAlone;
            if (isMine && _finder.FindPath(saved) is not null && registry.TryClaim(_owner, [saved.Key]) is null)
            {
                _loads[saved.Key] = Create(store, saved);
                EndControl(_loads[saved.Key]);
            }
        }
    }
}
