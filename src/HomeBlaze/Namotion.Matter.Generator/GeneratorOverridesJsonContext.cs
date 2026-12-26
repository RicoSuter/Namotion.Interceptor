using System.Text.Json;
using System.Text.Json.Serialization;

namespace Namotion.Matter.Generator;

[JsonSourceGenerationOptions(AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowDuplicateProperties = false)]
[JsonSerializable(typeof(GeneratorOverrides))]
internal sealed partial class GeneratorOverridesJsonContext : JsonSerializerContext;
