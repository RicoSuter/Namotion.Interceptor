using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Messaging;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Energy.Configuration.Notifications;

/// <summary>
/// Finds those who get the messages of an energy manager.
/// </summary>
internal static class NotificationRecipients
{
    /// <summary>
    /// Finds the configured recipients, or everybody in the installation when none is configured.
    /// </summary>
    public static INotificationPublisher[] Find(EnergyManager manager) => manager.NotificationTargets.Length > 0
        ? [.. manager.NotificationTargets.Select(path => Find(manager, path)).OfType<INotificationPublisher>()]
        : [.. ((IInterceptorSubject)manager).Context.TryGetService<ISubjectRegistry>()?.KnownSubjects.Keys.OfType<INotificationPublisher>() ?? []];

    /// <summary>
    /// Finds the configured paths that lead to nobody who can get messages.
    /// </summary>
    public static string[] FindMissingPaths(EnergyManager manager) => [.. manager.NotificationTargets.Where(path => Find(manager, path) is null)];

    private static INotificationPublisher? Find(EnergyManager manager, string path) =>
        manager.PathResolver.ResolveSubject(path, PathStyle.Canonical, manager) as INotificationPublisher;
}
