using System.Text.Json.Serialization;
using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Plugins.Models;

public class PluginEntry
{
    [Configuration]
    [JsonPropertyName("packageName")]
    public string PackageName { get; set; } = "";

    [Configuration]
    [JsonPropertyName("version")]
    public string? Version { get; set; }
}
