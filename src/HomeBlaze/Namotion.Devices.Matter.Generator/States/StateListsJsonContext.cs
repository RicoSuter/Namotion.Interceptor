using System.Text.Json;
using System.Text.Json.Serialization;

namespace Namotion.Devices.Matter.Generator.States;

[JsonSourceGenerationOptions(
    AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowDuplicateProperties = false, UseStringEnumConverter = true)]
[JsonSerializable(typeof(StateLists))]
internal sealed partial class StateListsJsonContext : JsonSerializerContext;
