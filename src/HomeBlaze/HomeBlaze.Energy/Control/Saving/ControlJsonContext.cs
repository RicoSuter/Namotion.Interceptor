using System.Text.Json.Serialization;
using HomeBlaze.Energy.Loads.Vehicles;
using HomeBlaze.Energy.Loads.Vehicles.Levels;

namespace HomeBlaze.Energy.Control.Saving;

[JsonSerializable(typeof(SavedLoad))]
[JsonSerializable(typeof(SavedCharger))]
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, WriteIndented = true,
    UseStringEnumConverter = true)]
internal sealed partial class ControlJsonContext : JsonSerializerContext;
