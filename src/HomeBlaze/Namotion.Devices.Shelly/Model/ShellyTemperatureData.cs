using System.Text.Json.Serialization;

namespace Namotion.Devices.Shelly.Model;

internal class ShellyTemperatureData
{
    [JsonPropertyName("tC")]
    public decimal? TemperatureCelsius { get; set; }
}
