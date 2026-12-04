using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Namotion.Devices.Shelly.Tests.Testing;

/// <summary>
/// Builds the <c>NotifyEvent</c> messages that the Bluetooth relay script makes a Shelly device send.
/// </summary>
internal static class ShellyBluetoothEvents
{
    /// <summary>Returns the event data as the relay script emits it, with the address in lower case like the device reports it.</summary>
    public static JsonObject Data(string macAddress, byte[] serviceData, int signalStrength = -67, string? name = "SBBT-002C") => new()
    {
        ["addr"] = macAddress.ToLowerInvariant(),
        ["rssi"] = signalStrength,
        ["name"] = name,
        ["data"] = Convert.ToBase64String(serviceData)
    };

    /// <summary>Returns the event data as a JSON element.</summary>
    public static JsonElement DataElement(string macAddress, byte[] serviceData, int signalStrength = -67, string? name = "SBBT-002C")
    {
        using var document = JsonDocument.Parse(Data(macAddress, serviceData, signalStrength, name).ToJsonString());
        return document.RootElement.Clone();
    }

    /// <summary>Returns a <c>NotifyEvent</c> message with one event, as UTF-8 JSON.</summary>
    public static byte[] Notification(JsonNode data, string component = "script:7", string eventName = ShellyDevice.BluetoothEventName)
    {
        var message = new JsonObject
        {
            ["src"] = "shellyplusuni-a0b1c2d3e4f5",
            ["dst"] = "HomeBlaze:192.0.2.10",
            ["method"] = "NotifyEvent",
            ["params"] = new JsonObject
            {
                ["ts"] = 1733300000.12,
                ["events"] = new JsonArray(new JsonObject
                {
                    ["component"] = component,
                    ["id"] = 7,
                    ["event"] = eventName,
                    ["data"] = data,
                    ["ts"] = 1733300000.12
                })
            }
        };

        return Encoding.UTF8.GetBytes(message.ToJsonString());
    }
}
