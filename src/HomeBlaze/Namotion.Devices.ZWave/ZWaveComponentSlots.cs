using System.Collections.Frozen;
using Namotion.Devices.ZWave.Mapping;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave;

/// <summary>Maps each component kind to the property of <see cref="ZWaveDevice"/> that holds its components.</summary>
internal static class ZWaveComponentSlots
{
    // The one place that maps a kind to the property that holds its components, in the order of reconciliation.
    private static readonly ZWaveComponentSlot[] Slots =
    [
        new ZWaveSingleComponentSlot<ZWaveBattery>(ZWaveComponentKind.Battery, static device => device.Battery, static (device, value) => device.Battery = value, static (device, key, source) => new ZWaveBattery(device, key, source)),
        new ZWaveSingleComponentSlot<ZWaveTamperSensor>(ZWaveComponentKind.Tamper, static device => device.Tamper, static (device, value) => device.Tamper = value, static (device, key, source) => new ZWaveTamperSensor(device, key, source)),
        new ZWaveDictionaryComponentSlot<int, ZWaveSwitch>(ZWaveComponentKind.Switch, static device => device.Switches, static (device, value) => device.Switches = value, EndpointKey, static (device, key, source) => new ZWaveSwitch(device, key, source)),
        new ZWaveDictionaryComponentSlot<int, ZWaveDimmer>(ZWaveComponentKind.Dimmer, static device => device.Dimmers, static (device, value) => device.Dimmers = value, EndpointKey, static (device, key, source) => new ZWaveDimmer(device, key, source)),
        new ZWaveDictionaryComponentSlot<int, ZWaveRollerShutter>(ZWaveComponentKind.RollerShutter, static device => device.RollerShutters, static (device, value) => device.RollerShutters = value, EndpointKey, static (device, key, source) => new ZWaveRollerShutter(device, key, source)),
        new ZWaveDictionaryComponentSlot<int, ZWaveMeter>(ZWaveComponentKind.Meter, static device => device.Meters, static (device, value) => device.Meters = value, EndpointKey, static (device, key, source) => new ZWaveMeter(device, key, source)),
        new ZWaveDictionaryComponentSlot<int, ZWaveTemperatureSensor>(ZWaveComponentKind.TemperatureSensor, static device => device.TemperatureSensors, static (device, value) => device.TemperatureSensors = value, EndpointKey, static (device, key, source) => new ZWaveTemperatureSensor(device, key, source)),
        new ZWaveDictionaryComponentSlot<int, ZWaveHumiditySensor>(ZWaveComponentKind.HumiditySensor, static device => device.HumiditySensors, static (device, value) => device.HumiditySensors = value, EndpointKey, static (device, key, source) => new ZWaveHumiditySensor(device, key, source)),
        new ZWaveDictionaryComponentSlot<int, ZWaveLightSensor>(ZWaveComponentKind.LightSensor, static device => device.LightSensors, static (device, value) => device.LightSensors = value, EndpointKey, static (device, key, source) => new ZWaveLightSensor(device, key, source)),
        new ZWaveDictionaryComponentSlot<int, ZWaveRainSensor>(ZWaveComponentKind.RainSensor, static device => device.RainSensors, static (device, value) => device.RainSensors = value, EndpointKey, static (device, key, source) => new ZWaveRainSensor(device, key, source)),
        new ZWaveDictionaryComponentSlot<int, ZWaveCarbonDioxideSensor>(ZWaveComponentKind.CarbonDioxideSensor, static device => device.CarbonDioxideSensors, static (device, value) => device.CarbonDioxideSensors = value, EndpointKey, static (device, key, source) => new ZWaveCarbonDioxideSensor(device, key, source)),
        new ZWaveDictionaryComponentSlot<int, ZWaveDoorSensor>(ZWaveComponentKind.DoorSensor, static device => device.DoorSensors, static (device, value) => device.DoorSensors = value, EndpointKey, static (device, key, source) => new ZWaveDoorSensor(device, key, source)),
        new ZWaveDictionaryComponentSlot<int, ZWavePresenceSensor>(ZWaveComponentKind.PresenceSensor, static device => device.PresenceSensors, static (device, value) => device.PresenceSensors = value, EndpointKey, static (device, key, source) => new ZWavePresenceSensor(device, key, source)),
        new ZWaveDictionaryComponentSlot<int, ZWaveWaterLeakSensor>(ZWaveComponentKind.WaterLeakSensor, static device => device.WaterLeakSensors, static (device, value) => device.WaterLeakSensors = value, EndpointKey, static (device, key, source) => new ZWaveWaterLeakSensor(device, key, source)),
        new ZWaveDictionaryComponentSlot<int, ZWaveSmokeSensor>(ZWaveComponentKind.SmokeSensor, static device => device.SmokeSensors, static (device, value) => device.SmokeSensors = value, EndpointKey, static (device, key, source) => new ZWaveSmokeSensor(device, key, source)),
        new ZWaveDictionaryComponentSlot<int, ZWaveCarbonMonoxideSensor>(ZWaveComponentKind.CarbonMonoxideSensor, static device => device.CarbonMonoxideSensors, static (device, value) => device.CarbonMonoxideSensors = value, EndpointKey, static (device, key, source) => new ZWaveCarbonMonoxideSensor(device, key, source)),
        new ZWaveDictionaryComponentSlot<int, ZWaveButton>(ZWaveComponentKind.Button, static device => device.Buttons, static (device, value) => device.Buttons = value, static key => key.Scene, static (device, key, source) => new ZWaveButton(device, key, source)),
        new ZWaveDictionaryComponentSlot<string, ZWaveNotification>(ZWaveComponentKind.Notification, static device => device.Notifications, static (device, value) => device.Notifications = value, EntryKey, static (device, key, source) => new ZWaveNotification(device, key, source)),
        new ZWaveDictionaryComponentSlot<string, ZWaveSensor>(ZWaveComponentKind.Sensor, static device => device.Sensors, static (device, value) => device.Sensors = value, EntryKey, static (device, key, source) => new ZWaveSensor(device, key, source))
    ];

    private static readonly FrozenDictionary<ZWaveComponentKind, ZWaveComponentSlot> SlotsByKind = Slots.ToFrozenDictionary(slot => slot.Kind);

    /// <summary>Gets the component of the key, or creates it when the device may create it from a report.</summary>
    public static ZWaveComponent? GetOrCreate(ZWaveDevice device, ZWaveComponentKey key, ZWaveCommandClassId source) =>
        SlotsByKind.TryGetValue(key.Kind, out var slot) ? slot.GetOrCreate(device, key, source) : null;

    /// <summary>Gets the component of the key, or null when the device has none.</summary>
    public static ZWaveComponent? Get(ZWaveDevice device, ZWaveComponentKey key) =>
        SlotsByKind.TryGetValue(key.Kind, out var slot) ? slot.Get(device, key) : null;

    /// <summary>Removes the component of the key and returns it, which the caller disposes; null when the device has none.</summary>
    public static ZWaveComponent? Remove(ZWaveDevice device, ZWaveComponentKey key) =>
        SlotsByKind.TryGetValue(key.Kind, out var slot) ? slot.Remove(device, key) : null;

    /// <summary>
    /// Creates the planned components that are missing and removes the ones the plan no longer contains, unless they are
    /// report-defined; returns the removed components, which the caller disposes.
    /// </summary>
    public static List<ZWaveComponent> Reconcile(ZWaveDevice device, ZWaveComponentPlan plan)
    {
        // Sorted once, so that every dictionary lists its components by endpoint, scene and name.
        var planned = plan.Components
            .OrderBy(entry => entry.Key.Endpoint)
            .ThenBy(entry => entry.Key.Scene)
            .ThenBy(entry => entry.Key.Name, StringComparer.Ordinal)
            .ToArray();

        var removed = new List<ZWaveComponent>();
        foreach (var slot in Slots)
        {
            slot.Reconcile(device, plan, planned, removed);
        }

        return removed;
    }

    /// <summary>Gets every component of the device.</summary>
    public static List<ZWaveComponent> GetComponents(ZWaveDevice device)
    {
        var components = new List<ZWaveComponent>();
        foreach (var slot in Slots)
        {
            slot.AddComponentsTo(device, components);
        }

        return components;
    }

    private static int EndpointKey(ZWaveComponentKey key) => key.Endpoint;

    private static string EntryKey(ZWaveComponentKey key) => key.EntryName;
}

/// <summary>The property of a device that holds the components of one kind.</summary>
internal abstract class ZWaveComponentSlot(ZWaveComponentKind kind)
{
    public ZWaveComponentKind Kind { get; } = kind;

    public abstract ZWaveComponent? GetOrCreate(ZWaveDevice device, ZWaveComponentKey key, ZWaveCommandClassId source);

    public abstract ZWaveComponent? Get(ZWaveDevice device, ZWaveComponentKey key);

    public abstract ZWaveComponent? Remove(ZWaveDevice device, ZWaveComponentKey key);

    public abstract void Reconcile(ZWaveDevice device, ZWaveComponentPlan plan, KeyValuePair<ZWaveComponentKey, ZWaveCommandClassId>[] planned, List<ZWaveComponent> removed);

    public abstract void AddComponentsTo(ZWaveDevice device, List<ZWaveComponent> components);
}

/// <summary>A nullable property that holds the one component of its kind a node can have.</summary>
internal sealed class ZWaveSingleComponentSlot<TComponent>(
    ZWaveComponentKind kind,
    Func<ZWaveDevice, TComponent?> get,
    Action<ZWaveDevice, TComponent?> set,
    Func<ZWaveDevice, ZWaveComponentKey, ZWaveCommandClassId, TComponent> create) : ZWaveComponentSlot(kind)
    where TComponent : ZWaveComponent
{
    public override ZWaveComponent? GetOrCreate(ZWaveDevice device, ZWaveComponentKey key, ZWaveCommandClassId source)
    {
        if (get(device) is { } existing)
        {
            return existing;
        }

        if (!device.CanCreate(key, source))
        {
            return null;
        }

        var component = create(device, key, source);
        set(device, component);
        return component;
    }

    public override ZWaveComponent? Get(ZWaveDevice device, ZWaveComponentKey key) => get(device);

    public override ZWaveComponent? Remove(ZWaveDevice device, ZWaveComponentKey key)
    {
        var existing = get(device);
        if (existing is not null)
        {
            set(device, null);
        }

        return existing;
    }

    public override void Reconcile(ZWaveDevice device, ZWaveComponentPlan plan, KeyValuePair<ZWaveComponentKey, ZWaveCommandClassId>[] planned, List<ZWaveComponent> removed)
    {
        var existing = get(device);
        foreach (var (key, source) in planned)
        {
            if (key.Kind == Kind)
            {
                if (existing is null)
                {
                    set(device, create(device, key, source));
                }

                return;
            }
        }

        if (existing is not null && !plan.IsReportDefined(existing.Key, existing.Source))
        {
            set(device, null);
            removed.Add(existing);
        }
    }

    public override void AddComponentsTo(ZWaveDevice device, List<ZWaveComponent> components)
    {
        if (get(device) is { } component)
        {
            components.Add(component);
        }
    }
}

/// <summary>
/// A dictionary property that holds the components of a kind by endpoint, scene or entry name. The dictionary is
/// replaced on every change, never mutated.
/// </summary>
internal sealed class ZWaveDictionaryComponentSlot<TKey, TComponent>(
    ZWaveComponentKind kind,
    Func<ZWaveDevice, Dictionary<TKey, TComponent>> get,
    Action<ZWaveDevice, Dictionary<TKey, TComponent>> set,
    Func<ZWaveComponentKey, TKey> getDictionaryKey,
    Func<ZWaveDevice, ZWaveComponentKey, ZWaveCommandClassId, TComponent> create) : ZWaveComponentSlot(kind)
    where TKey : notnull
    where TComponent : ZWaveComponent
{
    public override ZWaveComponent? GetOrCreate(ZWaveDevice device, ZWaveComponentKey key, ZWaveCommandClassId source)
    {
        var components = get(device);
        var dictionaryKey = getDictionaryKey(key);
        if (components.TryGetValue(dictionaryKey, out var component))
        {
            return component;
        }

        if (!device.CanCreate(key, source))
        {
            return null;
        }

        component = create(device, key, source);
        set(device, new Dictionary<TKey, TComponent>(components) { [dictionaryKey] = component });
        return component;
    }

    public override ZWaveComponent? Get(ZWaveDevice device, ZWaveComponentKey key) =>
        get(device).GetValueOrDefault(getDictionaryKey(key));

    public override ZWaveComponent? Remove(ZWaveDevice device, ZWaveComponentKey key)
    {
        var components = get(device);
        var dictionaryKey = getDictionaryKey(key);
        if (!components.TryGetValue(dictionaryKey, out var component))
        {
            return null;
        }

        var remaining = new Dictionary<TKey, TComponent>(components);
        remaining.Remove(dictionaryKey);
        set(device, remaining);
        return component;
    }

    public override void Reconcile(ZWaveDevice device, ZWaveComponentPlan plan, KeyValuePair<ZWaveComponentKey, ZWaveCommandClassId>[] planned, List<ZWaveComponent> removed)
    {
        var existing = get(device);
        var result = new Dictionary<TKey, TComponent>();
        var isChanged = false;
        foreach (var (key, source) in planned)
        {
            if (key.Kind != Kind)
            {
                continue;
            }

            var dictionaryKey = getDictionaryKey(key);
            if (existing.TryGetValue(dictionaryKey, out var component) && (component.Source == source || !key.IsActuator))
            {
                result[dictionaryKey] = component;
            }
            else
            {
                result[dictionaryKey] = create(device, key, source);
                isChanged = true;
            }
        }

        foreach (var (dictionaryKey, component) in existing)
        {
            if (result.TryGetValue(dictionaryKey, out var kept) && ReferenceEquals(kept, component))
            {
                continue;
            }

            if (!result.ContainsKey(dictionaryKey) && plan.IsReportDefined(component.Key, component.Source))
            {
                result[dictionaryKey] = component;
                continue;
            }

            removed.Add(component);
            isChanged = true;
        }

        if (isChanged)
        {
            set(device, result);
        }
    }

    public override void AddComponentsTo(ZWaveDevice device, List<ZWaveComponent> components)
    {
        foreach (var component in get(device).Values)
        {
            components.Add(component);
        }
    }
}
