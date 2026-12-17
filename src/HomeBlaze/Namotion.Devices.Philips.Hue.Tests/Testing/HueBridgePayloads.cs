using System.Text.Json;

namespace Namotion.Devices.Philips.Hue.Tests.Testing;

/// <summary>
/// Generates CLIP v2 resource payloads of a bridge with the given number of lights, rooms, zones, button devices and
/// motion sensors, in the shape a real bridge returns them, including the fields the SDK does not model.
/// </summary>
internal sealed class HueBridgePayloads
{
    private static readonly string[] LightModels = ["LCT015", "LWA001", "LTW010", "LCA008", "LTG002", "LCT012", "LWB010", "LOM001"];
    private static readonly string[] EffectValues = ["no_effect", "candle", "fire", "prism", "sparkle", "opal", "glisten", "underwater", "cosmos", "sunbeam", "enchant"];
    private static readonly DateTimeOffset ReportTime = new(2026, 12, 16, 23, 0, 0, TimeSpan.Zero);

    private readonly int _lightCount;
    private readonly int _roomCount;
    private readonly int _zoneCount;
    private readonly int _buttonDeviceCount;
    private readonly int _buttonsPerDevice;
    private readonly int _motionSensorCount;

    public HueBridgePayloads(int lightCount, int roomCount, int zoneCount, int buttonDeviceCount, int buttonsPerDevice, int motionSensorCount)
    {
        _lightCount = lightCount;
        _roomCount = roomCount;
        _zoneCount = zoneCount;
        _buttonDeviceCount = buttonDeviceCount;
        _buttonsPerDevice = buttonsPerDevice;
        _motionSensorCount = motionSensorCount;
    }

    public int DeviceCount => 1 + _lightCount + _buttonDeviceCount + _motionSensorCount;

    /// <summary>
    /// Gets the body of each polled resource path, with the first <paramref name="changedLightCount"/> lights in
    /// the given <paramref name="variant"/> (0 or 1): on and dimmed differently.
    /// </summary>
    public Dictionary<string, byte[]> Create(int changedLightCount, int variant)
    {
        return new Dictionary<string, byte[]>
        {
            ["/clip/v2/resource/zigbee_connectivity"] = Write(WriteZigbeeConnectivities),
            ["/clip/v2/resource/device_power"] = Write(WriteDevicePowers),
            ["/clip/v2/resource/device"] = Write(WriteDevices),
            ["/clip/v2/resource/room"] = Write(writer => WriteGroups(writer, "room")),
            ["/clip/v2/resource/zone"] = Write(writer => WriteGroups(writer, "zone")),
            ["/clip/v2/resource/light"] = Write(writer => WriteLights(writer, changedLightCount, variant)),
            ["/clip/v2/resource/button"] = Write(WriteButtons),
            ["/clip/v2/resource/motion"] = Write(WriteMotions),
            ["/clip/v2/resource/grouped_light"] = Write(WriteGroupedLights),
            ["/clip/v2/resource/temperature"] = Write(WriteTemperatures),
            ["/clip/v2/resource/light_level"] = Write(WriteLightLevels),
        };
    }

    // Kinds of IDs, so that every resource gets a distinct, stable ID.
    private enum Kind
    {
        Device = 1,
        Zigbee,
        Light,
        Entertainment,
        SoftwareUpdate,
        DevicePower,
        Button,
        Motion,
        Temperature,
        LightLevel,
        Room,
        Zone,
        GroupedLight,
        Bridge,
        BridgeHome
    }

    private static Guid Id(Kind kind, int index, int subIndex = 0) =>
        Guid.Parse($"{(int)kind:x8}-{subIndex:x4}-4000-8000-{index:x12}");

    // Devices are numbered: 0 the bridge, then the lights, then the button devices, then the motion sensors.
    private int FirstButtonDevice => 1 + _lightCount;

    private int FirstMotionDevice => FirstButtonDevice + _buttonDeviceCount;

    private static byte[] Write(Action<Utf8JsonWriter> writeData)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("errors");
            writer.WriteEndArray();
            writer.WriteStartArray("data");
            writeData(writer);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return stream.ToArray();
    }

    private static void WriteHeader(Utf8JsonWriter writer, Guid id, string idV1, Guid ownerId, string ownerType)
    {
        writer.WriteString("id", id);
        writer.WriteString("id_v1", idV1);
        writer.WriteStartObject("owner");
        writer.WriteString("rid", ownerId);
        writer.WriteString("rtype", ownerType);
        writer.WriteEndObject();
    }

    private static void WriteReference(Utf8JsonWriter writer, Guid id, string type)
    {
        writer.WriteStartObject();
        writer.WriteString("rid", id);
        writer.WriteString("rtype", type);
        writer.WriteEndObject();
    }

    private void WriteDevices(Utf8JsonWriter writer)
    {
        for (var device = 0; device < DeviceCount; device++)
        {
            writer.WriteStartObject();
            writer.WriteString("id", Id(Kind.Device, device));
            writer.WriteString("id_v1", device == 0 ? "" : "/lights/" + device);

            var (model, productName, archetype, name) =
                device == 0 ? ("BSB002", "Hue Bridge", "bridge_v2", "Hue Bridge") :
                device < FirstButtonDevice ? (LightModels[device % LightModels.Length], "Hue color lamp", "sultan_bulb", "Light " + device) :
                device < FirstMotionDevice ? ("RWL021", "Hue dimmer switch", "unknown_archetype", "Dimmer " + device) :
                ("SML001", "Hue motion sensor", "unknown_archetype", "Motion " + device);

            writer.WriteStartObject("product_data");
            writer.WriteString("model_id", model);
            writer.WriteString("manufacturer_name", "Signify Netherlands B.V.");
            writer.WriteString("product_name", productName);
            writer.WriteString("product_archetype", archetype);
            writer.WriteBoolean("certified", true);
            writer.WriteString("software_version", "1.122.8");
            writer.WriteString("hardware_platform_type", "100b-114");
            writer.WriteEndObject();

            writer.WriteStartObject("metadata");
            writer.WriteString("name", name);
            writer.WriteString("archetype", archetype);
            writer.WriteEndObject();

            writer.WriteStartObject("identify");
            writer.WriteEndObject();

            writer.WriteStartObject("usertest");
            writer.WriteString("status", "set");
            writer.WriteBoolean("usertest", false);
            writer.WriteEndObject();

            writer.WriteStartArray("services");
            if (device == 0)
            {
                WriteReference(writer, Id(Kind.Bridge, 0), "bridge");
                WriteReference(writer, Id(Kind.Zigbee, device), "zigbee_connectivity");
                WriteReference(writer, Id(Kind.Entertainment, device), "entertainment");
            }
            else if (device < FirstButtonDevice)
            {
                WriteReference(writer, Id(Kind.Zigbee, device), "zigbee_connectivity");
                WriteReference(writer, Id(Kind.Light, device), "light");
                WriteReference(writer, Id(Kind.Entertainment, device), "entertainment");
                WriteReference(writer, Id(Kind.SoftwareUpdate, device), "device_software_update");
            }
            else if (device < FirstMotionDevice)
            {
                WriteReference(writer, Id(Kind.Zigbee, device), "zigbee_connectivity");
                WriteReference(writer, Id(Kind.DevicePower, device), "device_power");
                for (var button = 0; button < _buttonsPerDevice; button++)
                {
                    WriteReference(writer, Id(Kind.Button, device, button), "button");
                }

                WriteReference(writer, Id(Kind.SoftwareUpdate, device), "device_software_update");
            }
            else
            {
                WriteReference(writer, Id(Kind.Zigbee, device), "zigbee_connectivity");
                WriteReference(writer, Id(Kind.DevicePower, device), "device_power");
                WriteReference(writer, Id(Kind.Motion, device), "motion");
                WriteReference(writer, Id(Kind.Temperature, device), "temperature");
                WriteReference(writer, Id(Kind.LightLevel, device), "light_level");
                WriteReference(writer, Id(Kind.SoftwareUpdate, device), "device_software_update");
            }

            writer.WriteEndArray();
            writer.WriteString("type", "device");
            writer.WriteEndObject();
        }
    }

    private void WriteZigbeeConnectivities(Utf8JsonWriter writer)
    {
        for (var device = 0; device < DeviceCount; device++)
        {
            writer.WriteStartObject();
            WriteHeader(writer, Id(Kind.Zigbee, device), "/lights/" + device, Id(Kind.Device, device), "device");
            writer.WriteString("status", "connected");
            writer.WriteString("mac_address", $"00:17:88:01:0{device % 10}:{device:x2}:3c:7e-0b");
            writer.WriteNumber("channel", 25);
            writer.WriteString("type", "zigbee_connectivity");
            writer.WriteEndObject();
        }
    }

    private void WriteDevicePowers(Utf8JsonWriter writer)
    {
        for (var device = FirstButtonDevice; device < DeviceCount; device++)
        {
            writer.WriteStartObject();
            WriteHeader(writer, Id(Kind.DevicePower, device), "/sensors/" + device, Id(Kind.Device, device), "device");
            writer.WriteStartObject("power_state");
            writer.WriteString("battery_state", "normal");
            writer.WriteNumber("battery_level", 60 + device % 40);
            writer.WriteEndObject();
            writer.WriteString("type", "device_power");
            writer.WriteEndObject();
        }
    }

    private void WriteLights(Utf8JsonWriter writer, int changedLightCount, int variant)
    {
        for (var device = 1; device < FirstButtonDevice; device++)
        {
            var model = LightModels[device % LightModels.Length];
            var isPlug = model == "LOM001";
            var hasColor = model is "LCT015" or "LCA008" or "LCT012";
            var hasTemperature = hasColor || model is "LTW010" or "LTG002";
            var isChanged = device <= changedLightCount && variant == 1;

            writer.WriteStartObject();
            WriteHeader(writer, Id(Kind.Light, device), "/lights/" + device, Id(Kind.Device, device), "device");

            writer.WriteStartObject("metadata");
            writer.WriteString("name", "Light " + device);
            writer.WriteString("archetype", "sultan_bulb");
            writer.WriteString("function", "mixed");
            writer.WriteEndObject();

            writer.WriteStartObject("product_data");
            writer.WriteString("function", "mixed");
            writer.WriteEndObject();

            writer.WriteStartObject("identify");
            writer.WriteEndObject();
            writer.WriteNumber("service_id", 0);

            writer.WriteStartObject("on");
            writer.WriteBoolean("on", isChanged || device % 3 == 0);
            writer.WriteEndObject();

            if (!isPlug)
            {
                writer.WriteStartObject("dimming");
                writer.WriteNumber("brightness", isChanged ? 42.5 : 100.0);
                writer.WriteNumber("min_dim_level", 0.2);
                writer.WriteEndObject();
                writer.WriteStartObject("dimming_delta");
                writer.WriteEndObject();
            }

            if (hasTemperature)
            {
                writer.WriteStartObject("color_temperature");
                writer.WriteNumber("mirek", isChanged ? 250 : 366);
                writer.WriteBoolean("mirek_valid", true);
                writer.WriteStartObject("mirek_schema");
                writer.WriteNumber("mirek_minimum", 153);
                writer.WriteNumber("mirek_maximum", 500);
                writer.WriteEndObject();
                writer.WriteEndObject();
                writer.WriteStartObject("color_temperature_delta");
                writer.WriteEndObject();
            }

            if (hasColor)
            {
                writer.WriteStartObject("color");
                writer.WriteStartObject("xy");
                writer.WriteNumber("x", isChanged ? 0.3127 : 0.4573);
                writer.WriteNumber("y", isChanged ? 0.329 : 0.41);
                writer.WriteEndObject();
                writer.WriteStartObject("gamut");
                WriteXy(writer, "red", 0.6915, 0.3083);
                WriteXy(writer, "green", 0.17, 0.7);
                WriteXy(writer, "blue", 0.1532, 0.0475);
                writer.WriteEndObject();
                writer.WriteString("gamut_type", "C");
                writer.WriteEndObject();
            }

            writer.WriteStartObject("dynamics");
            writer.WriteString("status", "none");
            writer.WriteStartArray("status_values");
            writer.WriteStringValue("none");
            writer.WriteStringValue("dynamic_palette");
            writer.WriteEndArray();
            writer.WriteNumber("speed", 0.0);
            writer.WriteBoolean("speed_valid", false);
            writer.WriteEndObject();

            writer.WriteStartObject("alert");
            writer.WriteStartArray("action_values");
            writer.WriteStringValue("breathe");
            writer.WriteEndArray();
            writer.WriteEndObject();

            writer.WriteStartObject("signaling");
            writer.WriteStartArray("signal_values");
            writer.WriteStringValue("no_signal");
            writer.WriteStringValue("on_off");
            if (hasColor)
            {
                writer.WriteStringValue("on_off_color");
                writer.WriteStringValue("alternating");
            }

            writer.WriteEndArray();
            writer.WriteEndObject();

            writer.WriteString("mode", "normal");

            if (hasColor)
            {
                writer.WriteStartObject("effects");
                WriteStrings(writer, "status_values", EffectValues);
                writer.WriteString("status", "no_effect");
                WriteStrings(writer, "effect_values", EffectValues);
                writer.WriteEndObject();

                writer.WriteStartObject("effects_v2");
                writer.WriteStartObject("action");
                WriteStrings(writer, "effect_values", EffectValues);
                writer.WriteEndObject();
                writer.WriteStartObject("status");
                writer.WriteString("effect", "no_effect");
                WriteStrings(writer, "effect_values", EffectValues);
                writer.WriteEndObject();
                writer.WriteEndObject();
            }

            if (hasTemperature)
            {
                writer.WriteStartObject("timed_effects");
                WriteStrings(writer, "status_values", ["no_effect", "sunrise", "sunset"]);
                writer.WriteString("status", "no_effect");
                WriteStrings(writer, "effect_values", ["no_effect", "sunrise", "sunset"]);
                writer.WriteEndObject();
            }

            writer.WriteStartObject("powerup");
            writer.WriteString("preset", "safety");
            writer.WriteBoolean("configured", true);
            writer.WriteStartObject("on");
            writer.WriteString("mode", "on");
            writer.WriteStartObject("on");
            writer.WriteBoolean("on", true);
            writer.WriteEndObject();
            writer.WriteEndObject();
            if (!isPlug)
            {
                writer.WriteStartObject("dimming");
                writer.WriteString("mode", "dimming");
                writer.WriteStartObject("dimming");
                writer.WriteNumber("brightness", 100.0);
                writer.WriteEndObject();
                writer.WriteEndObject();
            }

            writer.WriteEndObject();

            writer.WriteString("type", "light");
            writer.WriteEndObject();
        }
    }

    private static void WriteXy(Utf8JsonWriter writer, string name, double x, double y)
    {
        writer.WriteStartObject(name);
        writer.WriteNumber("x", x);
        writer.WriteNumber("y", y);
        writer.WriteEndObject();
    }

    private static void WriteStrings(Utf8JsonWriter writer, string name, string[] values)
    {
        writer.WriteStartArray(name);
        foreach (var value in values)
        {
            writer.WriteStringValue(value);
        }

        writer.WriteEndArray();
    }

    private void WriteGroups(Utf8JsonWriter writer, string type)
    {
        var isRoom = type == "room";
        var count = isRoom ? _roomCount : _zoneCount;
        for (var group = 0; group < count; group++)
        {
            writer.WriteStartObject();
            writer.WriteString("id", Id(isRoom ? Kind.Room : Kind.Zone, group));
            writer.WriteString("id_v1", "/groups/" + (isRoom ? group : 100 + group));

            // Rooms hold devices: the lights spread over them, and the switches and sensors. Zones hold lights.
            writer.WriteStartArray("children");
            if (isRoom)
            {
                for (var device = 1; device < DeviceCount; device++)
                {
                    if (device % count == group)
                    {
                        WriteReference(writer, Id(Kind.Device, device), "device");
                    }
                }
            }
            else
            {
                for (var light = 0; light < 6; light++)
                {
                    WriteReference(writer, Id(Kind.Light, 1 + (group * 5 + light) % _lightCount), "light");
                }
            }

            writer.WriteEndArray();

            writer.WriteStartArray("services");
            WriteReference(writer, Id(Kind.GroupedLight, isRoom ? group : 100 + group), "grouped_light");
            writer.WriteEndArray();

            writer.WriteStartObject("metadata");
            writer.WriteString("name", (isRoom ? "Room " : "Zone ") + group);
            writer.WriteString("archetype", isRoom ? "living_room" : "other");
            writer.WriteEndObject();

            writer.WriteString("type", type);
            writer.WriteEndObject();
        }
    }

    private void WriteGroupedLights(Utf8JsonWriter writer)
    {
        foreach (var (index, ownerKind, ownerIndex, ownerType) in Enumerable.Range(0, _roomCount).Select(room => (room, Kind.Room, room, "room"))
                     .Concat(Enumerable.Range(0, _zoneCount).Select(zone => (100 + zone, Kind.Zone, zone, "zone")))
                     .Append((1000, Kind.BridgeHome, 0, "bridge_home")))
        {
            writer.WriteStartObject();
            WriteHeader(writer, Id(Kind.GroupedLight, index), "/groups/" + index, Id(ownerKind, ownerIndex), ownerType);
            writer.WriteStartObject("on");
            writer.WriteBoolean("on", index % 2 == 0);
            writer.WriteEndObject();
            writer.WriteStartObject("dimming");
            writer.WriteNumber("brightness", 63.4);
            writer.WriteEndObject();
            writer.WriteStartObject("dimming_delta");
            writer.WriteEndObject();
            writer.WriteStartObject("color_temperature");
            writer.WriteEndObject();
            writer.WriteStartObject("color_temperature_delta");
            writer.WriteEndObject();
            writer.WriteStartObject("color");
            writer.WriteEndObject();
            writer.WriteStartObject("alert");
            writer.WriteStartArray("action_values");
            writer.WriteStringValue("breathe");
            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteStartObject("signaling");
            WriteStrings(writer, "signal_values", ["alternating", "on_off_color", "on_off", "no_signal"]);
            writer.WriteEndObject();
            writer.WriteStartObject("dynamics");
            writer.WriteEndObject();
            writer.WriteString("type", "grouped_light");
            writer.WriteEndObject();
        }
    }

    private void WriteButtons(Utf8JsonWriter writer)
    {
        for (var device = FirstButtonDevice; device < FirstMotionDevice; device++)
        {
            for (var button = 0; button < _buttonsPerDevice; button++)
            {
                writer.WriteStartObject();
                WriteHeader(writer, Id(Kind.Button, device, button), "/sensors/" + device, Id(Kind.Device, device), "device");
                writer.WriteStartObject("metadata");
                writer.WriteNumber("control_id", button + 1);
                writer.WriteEndObject();
                writer.WriteStartObject("button");
                writer.WriteString("last_event", "short_release");
                writer.WriteStartObject("button_report");
                writer.WriteString("updated", ReportTime.AddMinutes(-device - button));
                writer.WriteString("event", "short_release");
                writer.WriteEndObject();
                writer.WriteNumber("repeat_interval", 800);
                WriteStrings(writer, "event_values", ["initial_press", "repeat", "short_release", "long_release", "long_press"]);
                writer.WriteEndObject();
                writer.WriteString("type", "button");
                writer.WriteEndObject();
            }
        }
    }

    private void WriteMotions(Utf8JsonWriter writer)
    {
        for (var device = FirstMotionDevice; device < DeviceCount; device++)
        {
            writer.WriteStartObject();
            WriteHeader(writer, Id(Kind.Motion, device), "/sensors/" + device, Id(Kind.Device, device), "device");
            writer.WriteBoolean("enabled", true);
            writer.WriteStartObject("motion");
            writer.WriteBoolean("motion", false);
            writer.WriteBoolean("motion_valid", true);
            writer.WriteStartObject("motion_report");
            writer.WriteString("changed", ReportTime);
            writer.WriteBoolean("motion", false);
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteStartObject("sensitivity");
            writer.WriteString("status", "set");
            writer.WriteNumber("sensitivity", 2);
            writer.WriteNumber("sensitivity_max", 4);
            writer.WriteEndObject();
            writer.WriteString("type", "motion");
            writer.WriteEndObject();
        }
    }

    private void WriteTemperatures(Utf8JsonWriter writer)
    {
        for (var device = FirstMotionDevice; device < DeviceCount; device++)
        {
            writer.WriteStartObject();
            WriteHeader(writer, Id(Kind.Temperature, device), "/sensors/" + device, Id(Kind.Device, device), "device");
            writer.WriteBoolean("enabled", true);
            writer.WriteStartObject("temperature");
            writer.WriteNumber("temperature", 21.5);
            writer.WriteBoolean("temperature_valid", true);
            writer.WriteStartObject("temperature_report");
            writer.WriteString("changed", ReportTime);
            writer.WriteNumber("temperature", 21.5);
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteString("type", "temperature");
            writer.WriteEndObject();
        }
    }

    private void WriteLightLevels(Utf8JsonWriter writer)
    {
        for (var device = FirstMotionDevice; device < DeviceCount; device++)
        {
            writer.WriteStartObject();
            WriteHeader(writer, Id(Kind.LightLevel, device), "/sensors/" + device, Id(Kind.Device, device), "device");
            writer.WriteBoolean("enabled", true);
            writer.WriteStartObject("light");
            writer.WriteNumber("light_level", 18000);
            writer.WriteBoolean("light_level_valid", true);
            writer.WriteStartObject("light_level_report");
            writer.WriteString("changed", ReportTime);
            writer.WriteNumber("light_level", 18000);
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteString("type", "light_level");
            writer.WriteEndObject();
        }
    }
}
