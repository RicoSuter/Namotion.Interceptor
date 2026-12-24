using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Abstractions.Devices.Vehicles;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads.Vehicles;
using HomeBlaze.History;
using HomeBlaze.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Energy.Simulation.Setup;

/// <summary>
/// Finds the recorded properties behind the paths of a configuration and their paths in the history. A path that leads nowhere is no error,
/// because its device can still be loading. It is added to <see cref="Missing"/> and stands for itself, so that the rest can be checked.
/// </summary>
/// <param name="resolver">Resolves the paths in the graph.</param>
/// <param name="origin">The subject that relative paths start at.</param>
internal sealed class RecordedPaths(SubjectPathResolver resolver, IInterceptorSubject origin)
{
    private readonly Dictionary<string, string> _entries = new(StringComparer.Ordinal);
    private readonly List<(string Path, string Problem, bool IsFound)> _missing = [];

    /// <summary>
    /// The configured paths that cannot be used yet, and a sentence for each that names its entry. One that is found leads to a property of a
    /// device that is just being added, so it is not known yet whether history records it.
    /// </summary>
    public IReadOnlyCollection<(string Path, string Problem, bool IsFound)> Missing => _missing;

    /// <summary>
    /// Gets the entry of the configuration that a path in the history comes from.
    /// </summary>
    public string GetEntry(string historyPath) => _entries[historyPath];

    /// <summary>
    /// Gets the path in the history of a power in W.
    /// </summary>
    /// <param name="entry">The entry of the configuration, for messages.</param>
    /// <param name="setting">The setting with the path, for messages.</param>
    /// <param name="path">The configured path.</param>
    /// <exception cref="EnergyConfigurationException">The path is empty or used twice, or the property is not recorded or no such value.</exception>
    public string GetPower(string entry, string setting, string? path) => GetProperty(entry, setting, path, StateUnit.Watt);

    /// <summary>
    /// Gets the path in the history of a level from 0 to 1.
    /// </summary>
    /// <inheritdoc cref="GetPower" path="/param"/>
    /// <inheritdoc cref="GetPower" path="/exception"/>
    public string GetLevel(string entry, string setting, string? path) => GetProperty(entry, setting, path, StateUnit.Percent);

    /// <summary>
    /// Gets the paths in the history of a charger, and the charger itself, null while it is missing.
    /// </summary>
    /// <param name="entry">The entry of the configuration, for messages.</param>
    /// <param name="path">The configured path.</param>
    /// <exception cref="EnergyConfigurationException">The path is empty, leads to another kind of subject or the charger is used twice.</exception>
    public (string PowerPath, string IsPluggedInPath, IVehicleChargerState? Charger) GetCharger(string entry, string? path)
    {
        const string setting = "ChargerPath";
        ThrowIfEmpty(entry, setting, path);
        var subject = resolver.ResolveSubject(path!, PathStyle.Canonical, origin);
        if (subject is null)
        {
            return (GetMissing(entry, setting, path!, "vehicle charger"), path!, null);
        }

        if (subject is not IVehicleChargerState charger)
        {
            throw new EnergyConfigurationException($"{entry}: {setting} '{path}' leads to no vehicle charger.");
        }

        var power = subject.TryGetRegisteredProperty(nameof(IChargingState.ChargingPower));
        var isPluggedIn = subject.TryGetRegisteredProperty(nameof(IChargingState.IsPluggedIn));
        if (power is null || isPluggedIn is null)
        {
            return (GetMissing(entry, setting, path!, "vehicle charger"), path!, null);
        }

        return (GetHistoryPath(entry, setting, path!, power), GetHistoryPath(entry, setting, path!, isPluggedIn), charger);
    }

    /// <summary>
    /// Finds the path in the history of a property, or null when there is none. Nothing is reported as missing.
    /// </summary>
    public string? FindOwn(IInterceptorSubject subject, string propertyName) =>
        subject.TryGetRegisteredProperty(propertyName) is { } property && property.HasHistory() ? property.GetHistoryPath(resolver) : null;

    /// <summary>
    /// Gets the path in the history of the number of phases that a charger reports, or null when it reports none.
    /// </summary>
    public string? FindPhases(IVehicleChargerState? charger) =>
        charger is IInterceptorSubject subject
        && subject.TryGetRegisteredProperty(nameof(IVehicleChargerState.ChargingPhases)) is { } property
        && property.HasHistory()
            ? property.GetHistoryPath(resolver)
            : null;

    /// <summary>
    /// Gets the paths in the history of a car. Several chargers can have the same one.
    /// </summary>
    /// <param name="entry">The entry of the configuration, for messages.</param>
    /// <param name="path">The configured path.</param>
    /// <exception cref="EnergyConfigurationException">The path is empty or leads to another kind of subject, or a value of the car is not recorded.</exception>
    public (string LevelPath, string ChargeLimitPath, string IsPluggedInPath, string IsChargingPath) GetVehicle(string entry, string? path)
    {
        const string setting = "VehiclePath";
        ThrowIfEmpty(entry, setting, path);
        var subject = resolver.ResolveSubject(path!, PathStyle.Canonical, origin);
        if (subject is not null and not IVehicleChargingState)
        {
            throw new EnergyConfigurationException($"{entry}: {setting} '{path}' leads to no car that reports its charge level.");
        }

        var found = LiveVehicle.RecordedProperties.Select(name => subject?.TryGetRegisteredProperty(name)).OfType<RegisteredSubjectProperty>().ToArray();
        if (found.Length < LiveVehicle.RecordedProperties.Count || Array.Exists(found, property => property.GetHistoryPath(resolver) is null))
        {
            _missing.Add((path!, $"{entry}: {setting} '{path}' leads to no car.", IsFound: false));
            return (path!, path!, path!, path!);
        }

        // One problem is enough, because all of them are the one of the same car.
        _ = Array.TrueForAll(found, property => CheckHistory(entry, setting, path!, property));

        return (
            GetPath(nameof(IVehicleChargingState.BatteryLevel)),
            GetPath(nameof(IVehicleChargingState.ChargeLimit)),
            GetPath(nameof(IVehicleChargingState.IsPluggedIn)),
            GetPath(nameof(IVehicleChargingState.IsCharging)));

        string GetPath(string name) => found.First(property => property.Name == name).GetHistoryPath(resolver)!;
    }

    private string GetProperty(string entry, string setting, string? path, StateUnit unit)
    {
        ThrowIfEmpty(entry, setting, path);
        if (resolver.ResolveDisplayablePropertyFrom(path!, PathStyle.Canonical, origin) is not { } property)
        {
            // It never becomes a property, so there is nothing to wait for.
            if (resolver.ResolveSubject(path!, PathStyle.Canonical, origin) is not null)
            {
                var example = $"{path!.TrimEnd('/')}/{(unit == StateUnit.Watt ? "Power" : "Level")}";
                throw new EnergyConfigurationException(
                    $"{entry}: {setting} '{path}' leads to a subject. Add the name of its property, such as '{example}'.");
            }

            return GetMissing(entry, setting, path!, "property");
        }

        if (PropertyCheck.FindProblem(property, unit) is { } problem)
        {
            throw new EnergyConfigurationException($"{entry}: {setting} '{path}' {problem}.");
        }

        return GetHistoryPath(entry, setting, path!, property);
    }

    private string GetHistoryPath(string entry, string setting, string path, RegisteredSubjectProperty property)
    {
        if (!CheckHistory(entry, setting, path, property))
        {
            return Use(entry, property.GetHistoryPath(resolver) ?? $"{path}/{property.Name}");
        }

        return property.GetHistoryPath(resolver) is { } historyPath ? Use(entry, historyPath) : GetMissing(entry, setting, path, "property");
    }

    // False for a property that cannot be used yet. One that never will be is an error.
    private bool CheckHistory(string entry, string setting, string path, RegisteredSubjectProperty property)
    {
        if (property.HasHistory())
        {
            return true;
        }

        var problem = $"{entry}: {setting} '{path}' leads to {property.Name}, which history does not record.";
        if (!IsStillAdded(property))
        {
            throw new EnergyConfigurationException(problem);
        }

        _missing.Add((path, problem, IsFound: true));
        return false;
    }

    // A property can be found a moment before what is recorded of it is known. One that another subject adds while it runs has no declaration.
    private static bool IsStillAdded(RegisteredSubjectProperty property) =>
        property.TryGetAttribute(KnownAttributes.State) is null
        && (property.ReflectionAttributes.Count == 0 || property.ReflectionAttributes.Any(attribute => attribute is StateAttribute));

    private string GetMissing(string entry, string setting, string path, string target)
    {
        _missing.Add((path, $"{entry}: {setting} '{path}' leads to no {target}.", IsFound: false));
        return Use(entry, path);
    }

    private string Use(string entry, string path) => _entries.TryAdd(path, entry)
        ? path
        : throw new EnergyConfigurationException($"{entry}: the path '{path}' is already used by {_entries[path]}.");

    private static void ThrowIfEmpty(string entry, string setting, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new EnergyConfigurationException($"{entry}: {setting} is missing.");
        }
    }
}
