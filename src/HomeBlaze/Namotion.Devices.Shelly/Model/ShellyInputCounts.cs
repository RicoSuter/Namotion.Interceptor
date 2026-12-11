using System.Text.Json.Serialization;

namespace Namotion.Devices.Shelly.Model;

internal class ShellyInputCounts
{
    [JsonPropertyName("total")]
    public long Total { get; set; }
}
