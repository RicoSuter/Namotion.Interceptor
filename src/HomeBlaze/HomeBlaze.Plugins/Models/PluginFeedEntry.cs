using System.Text.Json.Serialization;
using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Plugins.Models;

public class PluginFeedEntry
{
    [Configuration]
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [Configuration]
    [JsonPropertyName("url")]
    public string Url { get; set; } = "";

    // Not a secret configuration property, which only a subject can have: the key stays in the file as plain text.
    [Configuration]
    [ExcludeFromExpressions]
    [JsonPropertyName("apiKey")]
    public string? ApiKey { get; set; }
}
