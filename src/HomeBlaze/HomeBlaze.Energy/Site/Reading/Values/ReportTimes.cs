using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Networking;
using HomeBlaze.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking.Derived;
using Namotion.Interceptor.Tracking.Parent;

namespace HomeBlaze.Energy.Site.Reading.Values;

/// <summary>
/// When a property was reported, and whether its device is there. The device is the nearest subject at or above the property that knows it.
/// </summary>
/// <param name="ReportedAt">The later of the last write and the last update of the device, null without both.</param>
/// <param name="ReadAt">The last update of the device, or the last write when the device does not tell it.</param>
/// <param name="WrittenAt">The last write, null for a calculated property, whose sources can be written without a change of it.</param>
/// <param name="HasDeviceTime">Whether the device tells when it was last updated.</param>
/// <param name="IsOffline">Whether the device reports that it is not connected.</param>
internal sealed record ReportTimes(
    DateTimeOffset? ReportedAt, DateTimeOffset? ReadAt, DateTimeOffset? WrittenAt, bool HasDeviceTime, bool IsOffline)
{
    /// <summary>
    /// Gets the times of a property. A calculated one, such as a sum or a property of a virtual subject, is as old as the device that has been silent for
    /// the longest among those that it is calculated from. Of one device, the newest value counts, because the others may just have stayed the same.
    /// </summary>
    public static ReportTimes Get(PropertyReference property)
    {
        var sources = new List<PropertyReference>();
        var visited = new HashSet<PropertyReference> { property };
        AddSources(property, visited, sources);

        // A calculation can leave out a device without connection, and then only its connection shows that something is missing.
        var isOffline = visited.Any(IsDisconnected);
        if (sources.Count == 0)
        {
            var own = GetOwn(property);
            return own with { IsOffline = own.IsOffline || isOffline };
        }

        var devices = sources.GroupBy(source => GetDevice(source.Subject), GetOwn).Select(GetNewest).ToArray();
        var oldest = devices.MinBy(device => device.ReportedAt ?? DateTimeOffset.MinValue)!;
        return oldest with
        {
            ReadAt = devices.Min(device => device.ReadAt ?? DateTimeOffset.MinValue),
            WrittenAt = null,
            IsOffline = isOffline || Array.Exists(devices, device => device.IsOffline)
        };
    }

    private static ReportTimes GetNewest(IEnumerable<ReportTimes> sources) => sources.Aggregate((first, second) => new ReportTimes(
        GetLater(first.ReportedAt, second.ReportedAt),
        GetLater(first.ReadAt, second.ReadAt),
        GetLater(first.WrittenAt, second.WrittenAt),
        first.HasDeviceTime || second.HasDeviceTime,
        first.IsOffline || second.IsOffline));

    private static DateTimeOffset? GetLater(DateTimeOffset? first, DateTimeOffset? second) => first is null || second > first ? second : first;

    // One that tells its time, otherwise the subject itself. A common connection does not make two meters one device, because one of them can be silent.
    private static object GetDevice(IInterceptorSubject subject) => (object?)subject.TryGetFirstParentOrSelf<ILastUpdatedProvider>() ?? subject;

    // Returns whether the property is a calculated one.
    private static bool AddSources(PropertyReference property, HashSet<PropertyReference> visited, List<PropertyReference> sources)
    {
        var requiredProperties = property.GetRequiredProperties();
        foreach (var required in requiredProperties)
        {
            if (visited.Add(required) && !AddSources(required, visited, sources) && IsReported(required))
            {
                sources.Add(required);
            }
        }

        return requiredProperties.Length > 0;
    }

    // A calculation also reads what can stay the same for good: a setting, the structure of the graph or the connection, which only decides about offline.
    private static bool IsReported(PropertyReference property) =>
        !IsConnection(property) && property.Subject.TryGetRegisteredProperty(property.Name) is { CanContainSubjects: false } registered && !registered.IsConfigurationProperty();

    private static bool IsConnection(PropertyReference property) => property is { Subject: IConnectionState, Name: nameof(IConnectionState.IsConnected) };

    private static bool IsDisconnected(PropertyReference property) => IsConnection(property) && property.Subject is IConnectionState { IsConnected: false };

    private static ReportTimes GetOwn(PropertyReference property)
    {
        var writtenAt = property.TryGetWriteTimestamp();
        var updatedAt = property.Subject.TryGetFirstParentOrSelf<ILastUpdatedProvider>()?.LastUpdated;
        return new ReportTimes(
            GetLater(writtenAt, updatedAt),
            updatedAt ?? writtenAt,
            writtenAt,
            updatedAt is not null,
            property.Subject.TryGetFirstParentOrSelf<IConnectionState>() is { IsConnected: false });
    }
}
