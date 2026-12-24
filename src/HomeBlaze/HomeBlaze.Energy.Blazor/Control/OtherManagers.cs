using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Energy.Blazor.Control;

/// <summary>Finds the energy managers that control wallboxes of another one, for example next to a copy that only compares settings.</summary>
internal static class OtherManagers
{
    /// <summary>Finds the other managers that control a wallbox of a manager now, with the names of their loads in this manager.</summary>
    /// <param name="manager">The manager.</param>
    /// <param name="resolver">Resolves the addresses of the wallboxes.</param>
    public static IReadOnlyList<(EnergyManager Manager, string[] LoadNames)> Find(EnergyManager manager, SubjectPathResolver resolver) =>
    [
        .. (((IInterceptorSubject)manager).Context.TryGetService<ISubjectRegistry>()?.KnownSubjects.Keys.OfType<EnergyManager>() ?? [])
            .Where(other => !ReferenceEquals(other, manager) && IsControlling(other))
            .Select(other => (Manager: other, LoadNames: FindCommon(manager, other, resolver)))
            .Where(other => other.LoadNames.Length > 0)
            .OrderBy(other => other.Manager.Title, StringComparer.CurrentCulture)
    ];

    private static bool IsControlling(EnergyManager manager) => manager is { IsEnabled: true, Control: ControlState.Active or ControlState.DataMissing };

    private static string[] FindCommon(EnergyManager manager, EnergyManager other, SubjectPathResolver resolver)
    {
        var devices = other.Loads.Values.Select(load => FindDevice(load, other)).OfType<IInterceptorSubject>().ToHashSet();
        return [.. manager.Loads.Where(load => FindDevice(load.Value, manager) is { } device && devices.Contains(device)).Select(load => load.Key)];

        IInterceptorSubject? FindDevice(FlexibleLoadAdapter? load, EnergyManager owner) =>
            load is ChargerLoad { ChargerPath: { Length: > 0 } path } ? resolver.ResolveSubject(path, PathStyle.Canonical, owner) : null;
    }
}
