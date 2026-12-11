using System.Text.Json.Serialization;

namespace Namotion.Devices.Shelly.Model;

internal class ShellyEnergyData
{
    [JsonPropertyName("total")]
    public decimal Total { get; set; }
}
