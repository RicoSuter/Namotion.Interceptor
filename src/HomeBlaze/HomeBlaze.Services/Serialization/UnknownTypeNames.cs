using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace HomeBlaze.Services.Serialization;

/// <summary>
/// Finds the <c>$type</c> names in a configuration value that no loaded type has, through the type metadata of the
/// serializer, so that a discriminator of another meaning, such as that of an automation trigger, is not taken for one.
/// </summary>
internal static class UnknownTypeNames
{
    /// <summary>Returns the names, each once, that the options cannot create a subject for; empty when there is none.</summary>
    public static IReadOnlyList<string> Find(string json, Type type, JsonSerializerOptions options)
    {
        using var document = JsonDocument.Parse(json);
        List<string>? names = null;
        VisitValue(document.RootElement, type, options, ref names);
        return names ?? (IReadOnlyList<string>)[];
    }

    private static void VisitValue(JsonElement value, Type type, JsonSerializerOptions options, ref List<string>? names)
    {
        if (value.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array))
        {
            return;
        }

        var typeInfo = options.GetTypeInfo(type);
        if (value.ValueKind == JsonValueKind.Object &&
            typeInfo.PolymorphismOptions is { } polymorphism &&
            value.TryGetProperty(ConfigurableSubjectSerializer.TypeDiscriminatorPropertyName, out var discriminator) &&
            discriminator.ValueKind == JsonValueKind.String)
        {
            var name = discriminator.GetString()!;
            var derivedType = polymorphism.DerivedTypes.FirstOrDefault(derived => derived.TypeDiscriminator as string == name).DerivedType;
            if (derivedType is null)
            {
                names ??= [];
                if (!names.Contains(name))
                {
                    names.Add(name);
                }

                return;
            }

            typeInfo = options.GetTypeInfo(derivedType);
        }

        switch (typeInfo.Kind)
        {
            case JsonTypeInfoKind.Object when value.ValueKind == JsonValueKind.Object:
                foreach (var property in typeInfo.Properties)
                {
                    if (value.TryGetProperty(property.Name, out var propertyValue))
                    {
                        VisitValue(propertyValue, property.PropertyType, options, ref names);
                    }
                }

                break;
            case JsonTypeInfoKind.Enumerable or JsonTypeInfoKind.Dictionary when typeInfo.ElementType is { } itemType:
                var items = value.ValueKind == JsonValueKind.Array
                    ? value.EnumerateArray()
                    : value.EnumerateObject().Select(entry => entry.Value);
                foreach (var item in items)
                {
                    VisitValue(item, itemType, options, ref names);
                }

                break;
        }
    }
}
