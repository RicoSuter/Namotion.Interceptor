using System.Collections.Immutable;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Simulation.Recording.Sources;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Energy.Simulation.Setup;

/// <summary>
/// Finds the other energy managers of the installation that have the same chargers. One of them can steer the chargers while this manager only simulates.
/// </summary>
internal static class OtherManagers
{
    /// <summary>
    /// Finds what they record about the chargers, also when they are switched off now. Always in the same order.
    /// </summary>
    /// <param name="manager">The manager that simulates.</param>
    /// <param name="loadIds">The names of its loads that count.</param>
    /// <param name="paths">Resolves the paths in the history.</param>
    public static ImmutableArray<RecordedSteering> Find(EnergyManager manager, IEnumerable<string> loadIds, RecordedPaths paths)
    {
        var others = ((IInterceptorSubject)manager).Context.TryGetService<ISubjectRegistry>()?.KnownSubjects.Keys
            .OfType<EnergyManager>().Where(other => !ReferenceEquals(other, manager)).ToArray() ?? [];
        if (others.Length == 0)
        {
            return [];
        }

        var loads = others.SelectMany(other => other.Loads.Values.Where(load => load is not null).Select(load => (Manager: other, Load: load, Device: load.FindDevice())))
            .Where(entry => entry.Device is not null).ToArray();
        return
        [
            .. loadIds
                .Select(loadId => (Id: loadId, Device: manager.Loads[loadId].FindDevice()))
                .SelectMany(own => loads.Where(other => ReferenceEquals(other.Device, own.Device)).Select(other => Create(own.Id, other.Manager, other.Load, paths)))
                .OfType<RecordedSteering>()
                .OrderBy(steering => steering.LoadId, StringComparer.Ordinal)
                .ThenBy(steering => steering.RequestedPowerPath, StringComparer.Ordinal)
        ];
    }

    private static RecordedSteering? Create(string loadId, EnergyManager manager, FlexibleLoadAdapter load, RecordedPaths paths) =>
        paths.FindOwn(manager, nameof(manager.IsControlling)) is { } isControllingPath
            ? new RecordedSteering(
                loadId,
                isControllingPath,
                paths.FindOwn(load, nameof(load.RequestedPower)),
                paths.FindOwn(load, nameof(load.ControlReason)),
                paths.FindOwn(load, nameof(load.RecordedControl)))
            : null;
}
