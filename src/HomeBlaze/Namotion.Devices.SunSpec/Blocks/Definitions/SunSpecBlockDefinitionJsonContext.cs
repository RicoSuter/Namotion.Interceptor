using System.Text.Json;
using System.Text.Json.Serialization;

namespace Namotion.Devices.SunSpec.Blocks.Definitions;

[JsonSourceGenerationOptions(AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip, RespectNullableAnnotations = true)]
[JsonSerializable(typeof(SunSpecBlockDefinition))]
internal sealed partial class SunSpecBlockDefinitionJsonContext : JsonSerializerContext;
