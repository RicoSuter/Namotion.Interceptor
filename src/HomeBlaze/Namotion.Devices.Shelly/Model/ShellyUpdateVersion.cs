using System.Text.Json.Serialization;

namespace Namotion.Devices.Shelly.Model;

internal class ShellyUpdateVersion
{
    [JsonPropertyName("version")]
    public string? Version { get; set; }
}
