using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Services;

/// <summary>
/// Decides whether a configurable subject takes a new configuration in place or is created again from it.
/// </summary>
public static class ConfigurationUpdatePolicy
{
    private static readonly ConditionalWeakTable<Type, string[]> RecreateOnChangeNames = new();

    /// <summary>
    /// Gets whether a subject of <paramref name="type"/> that took the configuration applied last can take
    /// <paramref name="json"/> in place: no key of <paramref name="appliedKeys"/> is missing from <paramref name="json"/>,
    /// and no property marked <see cref="ConfigurationAttribute.RecreateOnChange"/> changed its value.
    /// </summary>
    /// <param name="type">The type of the subject, which <paramref name="json"/> describes.</param>
    /// <param name="json">The new configuration, a JSON object; the result is unspecified for anything else.</param>
    /// <param name="appliedJson">
    /// The configuration applied last, or null when it is not known. The <see cref="ConfigurationAttribute.RecreateOnChange"/>
    /// comparison needs it: without it only the keys are checked.
    /// </param>
    /// <param name="appliedKeys">The top-level keys applied last that <paramref name="json"/> must keep, or null to check no keys.</param>
    /// <param name="naming">The naming of the keys of both configurations.</param>
    /// <param name="replaces">
    /// Whether the subject takes <paramref name="json"/> by replacing its configuration, so that a missing key takes its
    /// default, instead of updating it, so that a missing key keeps its value.
    /// </param>
    /// <exception cref="JsonException">A configuration that has to be read is not valid JSON.</exception>
    public static bool CanUpdateInPlace(
        Type type,
        string json,
        string? appliedJson,
        IReadOnlyCollection<string>? appliedKeys,
        ConfigurationNaming naming,
        bool replaces = false)
    {
        // Equal text changes no value, but the keys are still checked: they can be newer than the applied text.
        var isUnchangedText = string.Equals(json, appliedJson, StringComparison.Ordinal);
        var recreateOnChangeNames = GetRecreateOnChangeNames(type);
        var comparesValues = appliedJson is not null && !isUnchangedText && recreateOnChangeNames.Length > 0;
        if (appliedKeys is null && !comparesValues)
        {
            return true;
        }

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        // Updating in place sets only the keys that are present, so a removed key would keep its old value.
        foreach (var key in appliedKeys ?? [])
        {
            if (!root.TryGetProperty(key, out _))
            {
                return false;
            }
        }

        if (!comparesValues)
        {
            return true;
        }

        using var appliedDocument = JsonDocument.Parse(appliedJson!);
        var appliedRoot = appliedDocument.RootElement;
        if (appliedRoot.ValueKind != JsonValueKind.Object)
        {
            return true;
        }

        foreach (var declaredName in recreateOnChangeNames)
        {
            var name = ConfigurableSubjectSerializer.GetJsonName(declaredName, naming);
            var hasValue = root.TryGetProperty(name, out var value);
            var hadValue = appliedRoot.TryGetProperty(name, out var appliedValue);

            // A missing key keeps the value on update but takes the default on create and on replace, so absent after
            // null is unchanged on update only (the serializer omits nulls), while null after absent can replace a
            // non-null default.
            var isUnchanged = hasValue
                ? hadValue && JsonElement.DeepEquals(value, appliedValue)
                : !hadValue || (!replaces && appliedValue.ValueKind == JsonValueKind.Null);
            if (!isUnchanged)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Gets whether <paramref name="type"/> has a property marked <see cref="ConfigurationAttribute.RecreateOnChange"/>.
    /// </summary>
    public static bool HasRecreateOnChangeProperties(Type type) => GetRecreateOnChangeNames(type).Length > 0;

    private static string[] GetRecreateOnChangeNames(Type type) =>
        RecreateOnChangeNames.GetValue(type, static type => type
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.GetCustomAttribute<ConfigurationAttribute>(true)?.RecreateOnChange == true)
            .Select(property => property.Name)
            .ToArray());
}
