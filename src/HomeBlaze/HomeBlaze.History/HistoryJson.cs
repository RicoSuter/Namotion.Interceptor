using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace HomeBlaze.History;

/// <summary>
/// Serializes the value of a historizable type that is not a known scalar into the JSON the stores record.
/// </summary>
internal static class HistoryJson
{
    private static readonly JsonSerializerOptions SharedOptions = CreateOptions(typeInfoResolver: null);

    // Options cache a type info per serialized type, which would keep the types of an unloaded plugin alive, so a
    // collectible assembly gets its own options that die with it. Each gets its own resolver because options with equal
    // settings share one cache.
    private static readonly ConditionalWeakTable<Assembly, JsonSerializerOptions> OptionsByCollectibleAssembly = new();

    /// <summary>
    /// Serializes <paramref name="value"/> as <paramref name="declaredType"/>, writing only the members that type declares
    /// and NaN and infinities as the strings "NaN", "Infinity" and "-Infinity". Throws when the value cannot be
    /// serialized, for example for an unsupported member type.
    /// </summary>
    public static JsonElement Serialize(object value, Type declaredType) =>
        JsonSerializer.SerializeToElement(value, declaredType, GetOptions(declaredType));

    internal static JsonSerializerOptions GetOptions(Type declaredType)
    {
        var assembly = (Nullable.GetUnderlyingType(declaredType) ?? declaredType).Assembly;
        return assembly.IsCollectible
            ? OptionsByCollectibleAssembly.GetValue(assembly, static _ => CreateOptions(new DefaultJsonTypeInfoResolver()))
            : SharedOptions;
    }

    // These options define the stored shape. Changing them changes the shape of every new row while stored rows
    // keep the previous one.
    private static JsonSerializerOptions CreateOptions(IJsonTypeInfoResolver? typeInfoResolver) => new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        IncludeFields = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        TypeInfoResolver = typeInfoResolver
    };
}
