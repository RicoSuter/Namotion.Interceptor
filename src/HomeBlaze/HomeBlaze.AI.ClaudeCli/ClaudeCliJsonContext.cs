using System.Text.Json;
using System.Text.Json.Serialization;

namespace HomeBlaze.AI.ClaudeCli;

/// <summary>
/// Source-generated serialization metadata of the Claude CLI session file, with the same options as the agent data files.
/// </summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true)]
[JsonSerializable(typeof(ClaudeCliSessionFile))]
internal sealed partial class ClaudeCliJsonContext : JsonSerializerContext;
