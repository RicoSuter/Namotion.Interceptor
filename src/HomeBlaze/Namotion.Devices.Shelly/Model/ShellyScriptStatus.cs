using System.Text.Json.Serialization;

namespace Namotion.Devices.Shelly.Model;

/// <summary>
/// Status of a script:N component from Shelly.GetStatus.
/// </summary>
internal class ShellyScriptStatus
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("running")]
    public bool? IsRunning { get; set; }

    [JsonPropertyName("errors")]
    public string[]? Errors { get; set; }
}
