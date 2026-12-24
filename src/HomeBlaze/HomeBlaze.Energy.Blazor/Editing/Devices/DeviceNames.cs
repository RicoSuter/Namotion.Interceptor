using System.Text.RegularExpressions;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Devices.Vehicles;
using HomeBlaze.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking.Parent;

namespace HomeBlaze.Energy.Blazor.Editing.Devices;

/// <summary>Names devices and their values so that an owner recognizes them.</summary>
internal static partial class DeviceNames
{
    // Deeper nesting than any device has, which ends the search in a graph with a loop.
    private const int MaximumDepth = 10;

    /// <summary>The name of the value after the one of its device, such as "Grid (Simulated house), measured power".</summary>
    public static string Get(RegisteredSubjectProperty property, string path) =>
        $"{Get(property.Subject, path)}, {GetWords(property.GetDisplayName())}";

    /// <summary>
    /// The title of the device, with the one of the device that it is a part of in parentheses, or its path without a title.
    /// </summary>
    public static string Get(IInterceptorSubject subject, string path)
    {
        var titles = GetDeviceAndOwners(subject)
            .Select(device => (device as ITitleProvider)?.Title)
            .OfType<string>()
            .Where(title => title.Length > 0)
            .Distinct()
            .ToArray();
        return titles.Length switch
        {
            0 => path,
            1 => titles[0],
            _ => $"{titles[0]} ({titles[^1]})"
        };
    }

    /// <summary>
    /// The title of the car that a charge level belongs to, which often is only a part of it, or its path without a title.
    /// </summary>
    public static string GetCar(IInterceptorSubject subject, string path)
    {
        var car = GetDeviceAndOwners(subject).FirstOrDefault(device => device is IVehicle) ?? subject;
        return car is ITitleProvider { Title: { Length: > 0 } title } ? title : path;
    }

    /// <summary>The device itself, followed by the ones that it is a part of, up to the whole device.</summary>
    public static IEnumerable<IInterceptorSubject> GetDeviceAndOwners(IInterceptorSubject subject)
    {
        var current = subject;
        for (var depth = 0; depth < MaximumDepth; depth++)
        {
            yield return current;

            // The whole device, which is in a folder or another place that says nothing about it.
            if (current is IConfigurable || current.GetParents() is not [var parent, ..])
            {
                yield break;
            }

            current = parent.Property.Subject;
        }
    }

    /// <summary>The words of a name such as "MeasuredPower" in lower case.</summary>
    public static string GetWords(string name) =>
        WordStart().Replace(name, match => $" {match.Value.ToLowerInvariant()}") is { Length: > 0 } words ? char.ToLowerInvariant(words[0]) + words[1..] : name;

    [GeneratedRegex("(?<=[a-z0-9])[A-Z](?=[a-z])")]
    private static partial Regex WordStart();
}
