using System.Text.Json.Serialization;

namespace HomeBlaze.Energy.Loads.Chargers;

[JsonSerializable(typeof(ChargerChanges))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
internal sealed partial class ChargerChangesContext : JsonSerializerContext;
