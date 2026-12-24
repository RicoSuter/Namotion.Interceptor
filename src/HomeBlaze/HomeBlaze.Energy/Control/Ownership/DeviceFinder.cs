using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Control.Saving;
using HomeBlaze.Energy.Loads;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Energy.Control.Ownership;

/// <summary>
/// Finds the device of saved data, and the saved data of a device.
/// </summary>
/// <param name="manager">A manager in the graph of the devices.</param>
internal sealed class DeviceFinder(EnergyManager manager)
{
    /// <summary>
    /// Finds the canonical path of a saved device, or null while it is missing. With a serial number, it is found wherever it is. When several have it, the one
    /// at the last known path counts.
    /// </summary>
    public string? FindPath(DeviceRecord record)
    {
        var device = record.DevicePath.Length > 0 ? manager.PathResolver.ResolveSubject(record.DevicePath, PathStyle.Canonical) : null;
        var path = device is not null && CanBe(record, device) ? record.DevicePath : null;
        if (record.SerialNumber is null || (path is not null && DeviceIdentity.GetSerialNumber(device) is not null))
        {
            return path;
        }

        // A device that has not reported its number yet is only taken when no other one has it.
        return FindPath(record.DeviceKind, record.SerialNumber) ?? path;
    }

    /// <summary>
    /// Whether a saved device is there for certain. One whose serial number cannot be read can be any.
    /// </summary>
    public bool IsFound(DeviceRecord record) => FindPath(record) is { } path && !HasUnreadableNumber(path);

    /// <summary>
    /// Whether the serial number of the device at a canonical path cannot be read, because its library throws.
    /// </summary>
    public bool HasUnreadableNumber(string path)
    {
        _ = DeviceIdentity.GetSerialNumber(manager.PathResolver.ResolveSubject(path, PathStyle.Canonical), out var error);
        return error is not null;
    }

    /// <summary>
    /// Gets the key under which the data of a device is saved.
    /// </summary>
    /// <param name="store">The saved data. A device that has not reported its serial number yet is the one that was there last.</param>
    /// <param name="path">The canonical path of the device, which must exist.</param>
    public string GetKey(ControlStore store, string path)
    {
        var device = manager.PathResolver.ResolveSubject(path, PathStyle.Canonical);
        if (device is null)
        {
            return path;
        }

        var kind = DeviceIdentity.GetKind(device);
        return DeviceIdentity.GetSerialNumber(device) is { } serialNumber
            ? DeviceIdentity.GetKey(kind, serialNumber, path)
            : FindLastKey(store, kind, path) ?? path;
    }

    // Of the device that was at a path last.
    private static string? FindLastKey(ControlStore store, string kind, string path)
    {
        bool IsHere(DeviceRecord record) =>
            record.SerialNumber is not null && record.DeviceKind == kind && DeviceIdentity.IsSamePath(record.DevicePath, path);
        DeviceRecord? known = store.Loads.Where(IsHere).MaxBy(record => record.SentAt);
        known ??= store.Chargers.Where(IsHere).MaxBy(record => record.FollowedAt);
        return known?.Key;
    }

    private string? FindPath(string? kind, string serialNumber) => ((IInterceptorSubject)manager).Context.TryGetService<ISubjectRegistry>()?.KnownSubjects.Keys
        .Where(subject => DeviceIdentity.GetSerialNumber(subject) == serialNumber && DeviceIdentity.GetKind(subject) == kind)
        .Select(subject => manager.PathResolver.GetPath(subject, PathStyle.Canonical))
        .Where(path => path is not null)
        .Min(StringComparer.Ordinal);

    // A missing kind or number on one side says nothing.
    private static bool CanBe(DeviceRecord record, IInterceptorSubject device) =>
        (record.DeviceKind ?? DeviceIdentity.GetKind(device)) == DeviceIdentity.GetKind(device)
        && (record.SerialNumber is null || (DeviceIdentity.GetSerialNumber(device) ?? record.SerialNumber) == record.SerialNumber);
}
