using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Messaging;
using HomeBlaze.Energy.Blazor.Editing.Devices;
using HomeBlaze.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Energy.Blazor.Editing.Messages;

/// <summary>Finds everybody in the installation who can get messages.</summary>
internal static class MessageRecipients
{
    /// <summary>Finds the recipients with their addresses, in the order of their names.</summary>
    /// <param name="resolver">Finds the installation and the addresses.</param>
    /// <param name="values">Says who a chosen address leads to.</param>
    /// <param name="chosen">The addresses that are already chosen. Those that lead nowhere come last.</param>
    public static IReadOnlyList<(string Path, string Name)> Find(SubjectPathResolver resolver, DeviceValues values, IReadOnlyCollection<string> chosen)
    {
        // The context of the root, because an energy manager that is just being created has none yet.
        var subjects = resolver.ResolveSubject("/", PathStyle.Canonical)?.Context.TryGetService<ISubjectRegistry>()?.KnownSubjects.Keys.OfType<INotificationPublisher>() ?? [];
        var found = subjects
            .Cast<IInterceptorSubject>()
            .Select(subject => (Subject: subject, Path: chosen.FirstOrDefault(path => values.FindSubject(path) == subject) ?? resolver.GetPath(subject, PathStyle.Canonical)))
            .Where(recipient => recipient.Path is not null)
            .Select(recipient => (Path: recipient.Path!, Name: DeviceNames.Get(recipient.Subject, recipient.Path!)))
            .OrderBy(recipient => recipient.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
        return [.. found, .. chosen.Except(found.Select(recipient => recipient.Path)).Select(path => (path, $"{path} (not found)"))];
    }
}
