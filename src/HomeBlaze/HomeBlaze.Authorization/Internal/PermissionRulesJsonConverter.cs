using System.Text.Json;
using System.Text.Json.Serialization;
using Namotion.Interceptor.Authorization;

namespace HomeBlaze.Authorization.Internal;

/// <summary>
/// Reads and writes rules with options of their own: the configuration serializer writes only properties marked
/// <c>[Configuration]</c>, which the rules of the library do not have.
/// </summary>
internal sealed class PermissionRulesJsonConverter : JsonConverter<IReadOnlyList<PermissionRule>>
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerOptions.Web) { AllowDuplicateProperties = false };

    public override IReadOnlyList<PermissionRule>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        JsonSerializer.Deserialize<PermissionRule[]>(ref reader, Options);

    public override void Write(Utf8JsonWriter writer, IReadOnlyList<PermissionRule> value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value, Options);
}
