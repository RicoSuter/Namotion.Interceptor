using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Abstractions.Devices.Vehicles;
using HomeBlaze.Energy.Blazor.Editing.Devices;
using HomeBlaze.Energy.Blazor.Editing.Drafts;
using HomeBlaze.Energy.Loads.Vehicles;
using HomeBlaze.History;
using HomeBlaze.Services;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Energy.Blazor.Editing.Validation;

/// <summary>
/// Checks the addresses of a draft: they are entered, lead to the right kind of value and none is used twice, except for cars. One that leads nowhere is no problem,
/// because its device can be loading or offline.
/// </summary>
/// <param name="values">Resolves the addresses.</param>
internal sealed class AddressValidator(DeviceValues values)
{
    private readonly Dictionary<string, string> _labels = new(StringComparer.Ordinal);
    private readonly List<(string Label, EditSection Section)> _unresolved = [];

    /// <summary>What the checked addresses that lead nowhere are for, with the section that has them.</summary>
    public IReadOnlyList<(string Label, EditSection Section)> Unresolved => _unresolved;

    /// <param name="problems">Takes the problem, if there is one.</param>
    /// <param name="item">The part of the draft with the address.</param>
    /// <param name="setting">The name of the property with the address.</param>
    /// <param name="label">What the address is for, such as "Grid meter".</param>
    /// <param name="kind">What it must lead to.</param>
    /// <param name="path">The address.</param>
    public void Check(ProblemList problems, DraftItem item, string setting, string label, DeviceValueKind kind, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            problems.AddMissing(item, setting, label, "Still needed. Choose it from the list.");
            return;
        }

        var problem = kind switch
        {
            DeviceValueKind.Charger => CheckCharger(path, label),
            DeviceValueKind.Car => CheckCar(path),
            _ => CheckValue(path, label, kind)
        };
        if (problem is not null)
        {
            problems.Add(item, setting, label, problem);
        }
        else if (values.FindSubject(path) is null && (kind is DeviceValueKind.Charger or DeviceValueKind.Car || values.FindProperty(path) is null))
        {
            _unresolved.Add((label, problems.Section));
        }
    }

    private string? CheckCharger(string path, string label)
    {
        if (values.FindSubject(path) is not { } subject)
        {
            return Use(path, label);
        }

        if (subject is not IVehicleChargerState)
        {
            return "This is no wallbox. Choose one from the list.";
        }

        var properties = new[] { nameof(IChargingState.ChargingPower), nameof(IChargingState.IsPluggedIn) }
            .Select(name => subject.TryGetRegisteredProperty(name))
            .OfType<RegisteredSubjectProperty>()
            .ToArray();
        return properties.FirstOrDefault(property => !property.HasHistory()) is { } unrecorded
            ? $"HomeBlaze does not record the value {unrecorded.Name} of this wallbox."
            : properties.Select(property => Use(values.GetHistoryPath(property) ?? path, label)).FirstOrDefault(problem => problem is not null);
    }

    // Not whether it is used twice, because a car can charge at several wallboxes.
    private string? CheckCar(string path)
    {
        if (values.FindSubject(path) is not { } subject)
        {
            return null;
        }

        if (subject is not IVehicleChargingState)
        {
            return "This is no car that reports its charge level. Choose one from the list.";
        }

        var unrecorded = LiveVehicle.RecordedProperties
            .Select(name => subject.TryGetRegisteredProperty(name))
            .OfType<RegisteredSubjectProperty>()
            .FirstOrDefault(property => !property.HasHistory());
        return unrecorded is null ? null : $"HomeBlaze does not record the value {unrecorded.Name} of this car.";
    }

    private string? CheckValue(string path, string label, DeviceValueKind kind)
    {
        if (values.FindProperty(path) is { } property)
        {
            return CheckProperty(property, kind) ?? Use(values.GetHistoryPath(property) ?? path, label);
        }

        return values.FindSubject(path) is null
            ? Use(path, label)
            : "This is the address of a device. Choose one of its values from the list.";
    }

    private static string? CheckProperty(RegisteredSubjectProperty property, DeviceValueKind kind)
    {
        if (!DeviceValues.IsNumber(property))
        {
            return "This value is no number. Choose one from the list.";
        }

        var unit = property.GetStateMetadata()?.Unit ?? StateUnit.Default;
        if (unit != StateUnit.Default && unit != DeviceValues.GetUnit(kind))
        {
            return kind == DeviceValueKind.BatteryLevel
                ? "This value is no charge level. Choose one from the list."
                : "This value is no power in watts. Choose one from the list.";
        }

        return property.HasHistory() ? null : "HomeBlaze does not record this value. Choose one from the list.";
    }

    private string? Use(string path, string label) => _labels.TryAdd(path, label) ? null : $"Already used for: {_labels[path]}. Choose another one.";
}
