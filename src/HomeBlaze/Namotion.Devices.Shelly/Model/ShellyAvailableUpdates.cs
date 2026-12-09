using System.Text.Json.Serialization;

namespace Namotion.Devices.Shelly.Model;

internal class ShellyAvailableUpdates
{
    [JsonPropertyName("stable")]
    public ShellyUpdateVersion? Stable { get; set; }

    [JsonPropertyName("beta")]
    public ShellyUpdateVersion? Beta { get; set; }
}
