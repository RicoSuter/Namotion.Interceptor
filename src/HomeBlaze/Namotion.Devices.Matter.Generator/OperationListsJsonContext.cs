using System.Text.Json;
using System.Text.Json.Serialization;

namespace Namotion.Devices.Matter.Generator;

[JsonSourceGenerationOptions(AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip)]
[JsonSerializable(typeof(OperationLists))]
internal sealed partial class OperationListsJsonContext : JsonSerializerContext;
