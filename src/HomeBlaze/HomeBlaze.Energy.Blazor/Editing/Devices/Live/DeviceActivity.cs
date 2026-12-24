using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Networking;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Energy.Blazor.Editing.Devices.Live;

/// <summary>Finds out whether a device is connected and when it has reported a value.</summary>
internal static class DeviceActivity
{
    // Longer than devices need between two readings.
    private static readonly TimeSpan MaximumAge = TimeSpan.FromMinutes(10);

    /// <summary>Whether neither the device nor one that it is a part of reports that it is not connected.</summary>
    public static bool IsConnected(IInterceptorSubject device) =>
        !DeviceNames.GetDeviceAndOwners(device).Any(subject => subject is IConnectionState { IsConnected: false });

    /// <summary>
    /// Gets how long ago a value was reported, when that is longer than normal, otherwise null. A value that stays the same is only known to be current
    /// when its device says when it was read.
    /// </summary>
    public static TimeSpan? GetOutdatedAge(RegisteredSubjectProperty property, DateTimeOffset now)
    {
        var changed = property.Reference.TryGetWriteTimestamp();
        var read = DeviceNames.GetDeviceAndOwners(property.Subject).OfType<ILastUpdatedProvider>().FirstOrDefault()?.LastUpdated;
        var last = read is null || changed > read ? changed : read;
        return now - last is { } age && age > MaximumAge ? age : null;
    }
}
