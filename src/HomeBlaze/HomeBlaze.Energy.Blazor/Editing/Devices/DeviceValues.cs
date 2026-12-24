using System.Globalization;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Abstractions.Devices.Vehicles;
using HomeBlaze.Abstractions.Sensors;
using HomeBlaze.Energy.Blazor.Editing.Devices.Live;
using HomeBlaze.Energy.Loads.Vehicles;
using HomeBlaze.History;
using HomeBlaze.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Energy.Blazor.Editing.Devices;

/// <summary>Finds and reads the values of the installation that an energy manager can work with.</summary>
/// <param name="manager">The energy manager, where relative addresses start.</param>
/// <param name="resolver">Resolves the addresses.</param>
/// <param name="timeProvider">The clock that the age of values is compared with.</param>
internal sealed class DeviceValues(EnergyManager manager, SubjectPathResolver resolver, TimeProvider timeProvider)
{
    // Words in the name of a power that is a setting of a device or a limit and never measured.
    private static readonly string[] LimitWords = ["maximum", "minimum", "max", "min", "limit", "rated", "rating", "nominal", "target", "requested", "predicted"];
    private static readonly string[] CounterWords = ["count", "counter"];

    /// <summary>Finds all values of a kind, the best ones first.</summary>
    public IReadOnlyList<DeviceValue> Find(DeviceValueKind kind)
    {
        // The context of the root, because an energy manager that is just being created has none yet.
        var subjects = resolver.ResolveSubject("/", PathStyle.Canonical)?.Context.TryGetService<ISubjectRegistry>()?.KnownSubjects.Values.ToArray() ?? [];
        var values = kind switch
        {
            DeviceValueKind.Charger => subjects.Where(subject => subject.Subject is IVehicleChargerState).Select(subject => CreateDevice(subject.Subject, kind)),
            DeviceValueKind.Car => subjects.Where(subject => subject.Subject is IVehicleChargingState).Select(subject => CreateDevice(subject.Subject, kind)),
            _ => subjects.Where(subject => IsDevice(subject.Subject)).SelectMany(subject => FindProperties(subject, kind))
        };
        return [.. values.OfType<DeviceValue>().OrderBy(value => value.Rank).ThenBy(value => value.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(value => value.Path)];
    }

    /// <summary>Finds the property that an address leads to, or null.</summary>
    public RegisteredSubjectProperty? FindProperty(string? path) =>
        string.IsNullOrWhiteSpace(path) ? null : resolver.ResolveDisplayablePropertyFrom(path, PathStyle.Canonical, manager);

    /// <summary>Finds the device that an address leads to, or null.</summary>
    public IInterceptorSubject? FindSubject(string? path) =>
        string.IsNullOrWhiteSpace(path) ? null : resolver.ResolveSubject(path, PathStyle.Canonical, manager);

    /// <summary>Reads the last number at an address.</summary>
    public LiveReading Read(string? path) => FindProperty(path) is { } property
        ? new LiveReading(ReadNumber(property), DeviceActivity.GetOutdatedAge(property, timeProvider.GetUtcNow()), DeviceActivity.IsConnected(property.Subject))
        : new LiveReading(Value: null, OutdatedAge: null, IsConnected: true);

    /// <summary>The present time, which the age of a value is compared with.</summary>
    public DateTimeOffset Now => timeProvider.GetUtcNow();

    /// <summary>Reads the last charge level of a car with the time at which it was measured, or null without one.</summary>
    public (decimal Level, DateTimeOffset MeasuredAt)? ReadCar(string? path) =>
        FindSubject(path) is IVehicleChargingState car ? LiveVehicle.ReadLevel(car) : null;

    /// <summary>Finds the size of the battery in kWh that a car estimates, or null when it does not.</summary>
    public decimal? FindBatteryCapacity(string? path) => FindSubject(path) is IVehicleBatteryCapacityState { EstimatedBatteryCapacity: > 0m and var capacity }
        ? Math.Round(capacity / 1000m, 1)
        : null;

    private static decimal? ReadNumber(RegisteredSubjectProperty property)
    {
        if (!IsNumber(property) || property.GetValue() is not { } value)
        {
            return null;
        }

        try
        {
            return Convert.ToDecimal(value, CultureInfo.InvariantCulture);
        }
        catch (OverflowException)
        {
            // A device can report a floating point number that is none, such as NaN.
            return null;
        }
    }

    /// <summary>The name of what an address leads to, or the address itself while it leads nowhere.</summary>
    public string GetName(DeviceValueKind kind, string path)
    {
        if (kind is DeviceValueKind.Charger or DeviceValueKind.Car)
        {
            return FindSubject(path) is { } subject ? GetDeviceName(kind, subject, path) : path;
        }

        return FindProperty(path) is { } property ? DeviceNames.Get(property, path) : path;
    }

    private static string GetDeviceName(DeviceValueKind kind, IInterceptorSubject subject, string path) =>
        kind == DeviceValueKind.Car ? DeviceNames.GetCar(subject, path) : DeviceNames.Get(subject, path);

    /// <summary>Gets the path under which history records a property, or null.</summary>
    public string? GetHistoryPath(RegisteredSubjectProperty property) => property.GetHistoryPath(resolver);

    /// <summary>Whether a property holds a number.</summary>
    public static bool IsNumber(RegisteredSubjectProperty property)
    {
        var type = Nullable.GetUnderlyingType(property.Type) ?? property.Type;
        return !type.IsEnum && Type.GetTypeCode(type) is >= TypeCode.SByte and <= TypeCode.Decimal;
    }

    /// <summary>The unit that values of a kind have.</summary>
    public static StateUnit GetUnit(DeviceValueKind kind) => kind == DeviceValueKind.BatteryLevel ? StateUnit.Percent : StateUnit.Watt;

    // What an energy manager calculates is no value of the house.
    private static bool IsDevice(IInterceptorSubject subject) => subject.GetType().Assembly != typeof(EnergyManager).Assembly;

    private IEnumerable<DeviceValue?> FindProperties(RegisteredSubject subject, DeviceValueKind kind)
    {
        foreach (var property in subject.Properties)
        {
            if (!IsNumber(property) || !property.HasHistory())
            {
                continue;
            }

            var unit = property.GetStateMetadata()?.Unit ?? StateUnit.Default;
            if ((unit == GetUnit(kind) || unit == StateUnit.Default) && CanBeMeant(property, kind))
            {
                yield return GetHistoryPath(property) is { } path
                    ? new DeviceValue(path, DeviceNames.Get(property, path), GetRank(property, unit, kind))
                    : null;
            }
        }
    }

    // A car is neither a meter nor a battery of the house, a counter is no power, and the energy manager accepts only levels from 0 to 1.
    private static bool CanBeMeant(RegisteredSubjectProperty property, DeviceValueKind kind)
    {
        if (property.Subject is IChargingState || property.GetStateMetadata() is { IsCumulative: true } || HasWord(property, CounterWords))
        {
            return false;
        }

        return kind == DeviceValueKind.BatteryLevel ? ReadNumber(property) is null or (>= 0m and <= 1m) : !HasWord(property, LimitWords);
    }

    private static bool HasWord(RegisteredSubjectProperty property, string[] words) =>
        $"{DeviceNames.GetWords(property.Name)} {DeviceNames.GetWords(property.GetDisplayName())}".Split(' ').Intersect(words, StringComparer.OrdinalIgnoreCase).Any();

    // A phone or a sensor has a level without a power, and an uninterruptible power supply is no battery for the house.
    private static bool IsHouseBattery(IInterceptorSubject subject) =>
        subject is IBatteryState and not IUninterruptiblePowerSupply
        && (subject.TryGetRegisteredSubject()?.Properties.Any(property => IsNumber(property) && property.GetStateMetadata()?.Unit == StateUnit.Watt) ?? false);

    private static int GetRank(RegisteredSubjectProperty property, StateUnit unit, DeviceValueKind kind) => (kind, property.Subject) switch
    {
        _ when unit == StateUnit.Default => DeviceValue.OnlyWhenSearchedRank,
        (DeviceValueKind.GridPower, IPowerMeter { TotalExportedEnergy: not null }) when property.Name == nameof(IPowerMeter.MeasuredPower) => 0,
        (DeviceValueKind.GridPower or DeviceValueKind.SolarPower, IPowerMeter) when property.Name == nameof(IPowerMeter.MeasuredPower) => 1,
        (DeviceValueKind.BatteryPower, { } subject) when IsHouseBattery(subject) => 0,
        (DeviceValueKind.BatteryLevel, IBatteryState subject) when property.Name == nameof(IBatteryState.BatteryLevel) =>
            IsHouseBattery((IInterceptorSubject)subject) ? 0 : 1,
        (DeviceValueKind.BatteryLevel, _) => DeviceValue.OnlyWhenSearchedRank,
        _ => 2
    };

    private DeviceValue? CreateDevice(IInterceptorSubject subject, DeviceValueKind kind) =>
        resolver.GetPath(subject, PathStyle.Canonical) is { } path ? new DeviceValue(path, GetName(kind, path), Rank: 0) : null;
}
