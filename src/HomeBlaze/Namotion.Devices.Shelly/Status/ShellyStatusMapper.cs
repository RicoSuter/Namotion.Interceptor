using System.Text.Json;
using Namotion.Devices.Shelly.Model;

namespace Namotion.Devices.Shelly.Status;

/// <summary>
/// Maps a status of a <see cref="ShellyDevice"/>, from a poll or a WebSocket notification, to its component subjects,
/// energy meter and network values.
/// </summary>
internal sealed class ShellyStatusMapper
{
    private readonly ShellyDevice _device;
    private readonly Lock _updateLock;

    private string? _ethernetIpAddress;
    private string? _wifiIpAddress;
    private int? _wifiSignalStrength;

    public ShellyStatusMapper(ShellyDevice device, Lock updateLock)
    {
        _device = device;
        _updateLock = updateLock;
    }

    // Both guarded by the update lock: set by parsing, read by the synchronization.
    public bool HasEnergyData { get; private set; }
    public bool HasBluetooth { get; private set; }

    public void Apply(JsonElement root, bool isPartialUpdate = false)
    {
        lock (_updateLock)
        {
            ApplyCore(root, isPartialUpdate);
        }
    }

    private void ApplyCore(JsonElement root, bool isPartialUpdate)
    {
        List<(int index, ShellySwitchStatus status)>? switches = null;
        List<(int index, ShellyCoverStatus status)>? covers = null;
        List<(int index, ShellyInputStatus status)>? inputs = null;
        List<(int index, ShellyTemperatureStatus status)>? temperatures = null;
        ShellyEmStatus? emStatus = null;
        ShellyEmDataStatus? emDataStatus = null;
        List<(int index, ShellyScriptStatus status)>? scripts = null;
        var isNetworkChanged = false;
        var hasSystemStatus = false;

        foreach (var property in root.EnumerateObject())
        {
            var (componentType, index) = ParseComponentKey(property.Name);
            switch (componentType)
            {
                case "switch":
                    var switchStatus = property.Value.Deserialize<ShellySwitchStatus>();
                    if (switchStatus != null)
                        (switches ??= []).Add((index, switchStatus));
                    break;

                case "cover":
                    var coverStatus = property.Value.Deserialize<ShellyCoverStatus>();
                    if (coverStatus != null)
                        (covers ??= []).Add((index, coverStatus));
                    break;

                case "input":
                    var inputStatus = property.Value.Deserialize<ShellyInputStatus>();
                    if (inputStatus != null)
                        (inputs ??= []).Add((index, inputStatus));
                    break;

                case "temperature":
                    var tempStatus = property.Value.Deserialize<ShellyTemperatureStatus>();
                    if (tempStatus != null)
                        (temperatures ??= []).Add((index, tempStatus));
                    break;

                case "em":
                    emStatus = property.Value.Deserialize<ShellyEmStatus>();
                    break;

                case "emdata":
                    emDataStatus = property.Value.Deserialize<ShellyEmDataStatus>();
                    if (emDataStatus != null)
                        HasEnergyData = true;
                    break;

                case "script":
                    var scriptStatus = property.Value.Deserialize<ShellyScriptStatus>();
                    if (scriptStatus != null)
                        (scripts ??= []).Add((index, scriptStatus));
                    break;

                // Only a device with Bluetooth reports the ble component.
                case "ble":
                    HasBluetooth = true;
                    break;

                case "sys":
                    hasSystemStatus = true;
                    var sysStatus = property.Value.Deserialize<ShellySysStatus>();
                    if (sysStatus != null)
                        UpdateSysStatus(sysStatus);
                    break;

                // Pushes contain only the changed fields (e.g. rssi alone), so a missing field keeps its value.
                case "eth":
                    if (property.Value.TryGetProperty("ip", out var ethernetIp))
                        _ethernetIpAddress = GetStringOrNull(ethernetIp);
                    isNetworkChanged = true;
                    break;

                case "wifi":
                    if (property.Value.TryGetProperty("sta_ip", out var wifiIp))
                        _wifiIpAddress = GetStringOrNull(wifiIp);
                    if (property.Value.TryGetProperty("rssi", out var rssi))
                        _wifiSignalStrength = rssi.ValueKind == JsonValueKind.Number ? rssi.GetInt32() : null;
                    isNetworkChanged = true;
                    break;
            }
        }

        if (isNetworkChanged)
            UpdateNetworkAdapter();

        // A partial status (NotifyStatus) contains only the changed components, so a missing type keeps its children.
        // A Shelly.GetStatus result contains every component and always sys, so a missing type there has none, such as
        // after a profile change. A response without sys is not trusted to be complete.
        var isCompleteStatus = !isPartialUpdate && hasSystemStatus;
        if (switches != null || (isCompleteStatus && _device.Switches.Length > 0))
            UpdateSwitches(switches ?? [], isPartialUpdate);
        if (covers != null || (isCompleteStatus && _device.Covers.Length > 0))
            UpdateCovers(covers ?? [], isPartialUpdate);
        if (inputs != null || (isCompleteStatus && _device.Inputs.Length > 0))
            UpdateInputs(inputs ?? [], isPartialUpdate);
        if (temperatures != null || (isCompleteStatus && _device.TemperatureSensors.Length > 0))
            UpdateTemperatureSensors(temperatures ?? [], isPartialUpdate);
        if (emStatus != null || emDataStatus != null)
            UpdateEnergyMeter(emStatus, emDataStatus);
        else if (isCompleteStatus && _device.EnergyMeter != null)
            RemoveEnergyMeter();

        // Also called without script components: a complete status without the managed script means it was deleted.
        _device.ManagedScripts.ApplyStatus(scripts, isPartialUpdate: !isCompleteStatus);
    }

    /// <summary>
    /// Removes the component subjects and the energy meter. The caller holds the update lock.
    /// </summary>
    public void RemoveComponents()
    {
        foreach (var switchSubject in _device.Switches)
            switchSubject.Dispose();

        _device.Switches = [];
        _device.Covers = [];
        _device.Inputs = [];
        _device.TemperatureSensors = [];
        _device.EnergyMeter = null;
    }

    /// <summary>
    /// Clears the values of the components, the energy meter and the device but keeps the component subjects, so that
    /// references to them stay valid while the device is unreachable. The caller holds the update lock.
    /// </summary>
    public void ClearValues()
    {
        foreach (var switchSubject in _device.Switches)
            switchSubject.ClearValues();
        foreach (var cover in _device.Covers)
            cover.ClearValues();
        foreach (var input in _device.Inputs)
            input.ClearValues();
        foreach (var sensor in _device.TemperatureSensors)
            sensor.ClearValues();
        _device.EnergyMeter?.ClearValues();

        _device.Uptime = null;
        HasEnergyData = false;
        HasBluetooth = false;

        _ethernetIpAddress = null;
        _wifiIpAddress = null;
        _wifiSignalStrength = null;
        UpdateNetworkAdapter();
    }

    private void UpdateNetworkAdapter()
    {
        _device.IpAddress = _ethernetIpAddress ?? _wifiIpAddress;
        _device.IsWireless = _ethernetIpAddress != null ? false : _wifiIpAddress != null ? true : null;
        _device.SignalStrength = _device.IsWireless == true ? _wifiSignalStrength : null;
    }

    private void RemoveEnergyMeter()
    {
        // A meter that appears again must be read like a new one, or its totals stay null until the configuration changes.
        _device.EnergyMeter = null;
        _device.VirtualEnergyCounters.Reset();
    }

    private static bool HasSameIndices<TChild, TStatus>(TChild[] children, List<(int index, TStatus status)> ordered, Func<TChild, int> getIndex)
    {
        if (children.Length != ordered.Count)
            return false;

        for (var position = 0; position < children.Length; position++)
        {
            if (getIndex(children[position]) != ordered[position].index)
                return false;
        }

        return true;
    }

    private static string? GetStringOrNull(JsonElement element) =>
        element.ValueKind == JsonValueKind.String ? element.GetString() : null;

    internal static (string componentType, int index) ParseComponentKey(string key)
    {
        var colonIndex = key.IndexOf(':');
        if (colonIndex < 0)
            return (key, 0);

        var componentType = key[..colonIndex];
        if (int.TryParse(key[(colonIndex + 1)..], out var index))
            return (componentType, index);

        return (key, 0);
    }

    private void UpdateSwitches(List<(int index, ShellySwitchStatus status)> switchData, bool isPartialUpdate)
    {
        if (switchData.Count == 0 && _device.Switches.Length == 0)
            return;

        if (!isPartialUpdate)
        {
            var ordered = switchData.OrderBy(s => s.index).ToList();

            if (!HasSameIndices(_device.Switches, ordered, static child => child.Index))
            {
                foreach (var oldSwitch in _device.Switches)
                    oldSwitch.Dispose();
                _device.Switches = ordered.Select(s => new ShellySwitch(_device, s.index)).ToArray();
            }

            for (var i = 0; i < ordered.Count; i++)
            {
                var status = ordered[i].status;
                var previousIsOn = _device.Switches[i].IsOn;

                _device.Switches[i].IsOn = status.IsOutputOn;
                _device.Switches[i].Source = status.Source;
                _device.Switches[i].MeasuredPower = status.ActivePower;
                _device.Switches[i].TotalImportedEnergy = status.ActiveEnergy?.Total;
                _device.Switches[i].TotalExportedEnergy = status.ReturnedActiveEnergy?.Total;
                _device.Switches[i].ElectricalVoltage = status.Voltage;
                _device.Switches[i].ElectricalCurrent = status.Current;
                _device.Switches[i].Temperature = status.Temperature?.TemperatureCelsius;
                _device.Switches[i].LastUpdated = DateTimeOffset.UtcNow;

                if (previousIsOn != null && status.IsOutputOn != null && previousIsOn != status.IsOutputOn)
                    _device.Switches[i].PublishSwitchEvent();
            }
        }
        else
        {
            foreach (var (componentIndex, status) in switchData)
            {
                var sw = _device.Switches.FirstOrDefault(s => s.Index == componentIndex);
                if (sw == null) continue;

                var previousIsOn = sw.IsOn;
                if (status.IsOutputOn != null) sw.IsOn = status.IsOutputOn;
                if (status.Source != null) sw.Source = status.Source;
                if (status.ActivePower != null) sw.MeasuredPower = status.ActivePower;
                if (status.ActiveEnergy != null) sw.TotalImportedEnergy = status.ActiveEnergy.Total;
                if (status.ReturnedActiveEnergy != null) sw.TotalExportedEnergy = status.ReturnedActiveEnergy.Total;
                if (status.Voltage != null) sw.ElectricalVoltage = status.Voltage;
                if (status.Current != null) sw.ElectricalCurrent = status.Current;
                if (status.Temperature != null) sw.Temperature = status.Temperature.TemperatureCelsius;
                sw.LastUpdated = DateTimeOffset.UtcNow;

                if (previousIsOn != null && previousIsOn != sw.IsOn)
                    sw.PublishSwitchEvent();
            }
        }
    }

    private void UpdateCovers(List<(int index, ShellyCoverStatus status)> coverData, bool isPartialUpdate)
    {
        if (coverData.Count == 0 && _device.Covers.Length == 0)
            return;

        if (!isPartialUpdate)
        {
            var ordered = coverData.OrderBy(c => c.index).ToList();

            if (!HasSameIndices(_device.Covers, ordered, static child => child.Index))
            {
                _device.Covers = ordered.Select(c => new ShellyCover(_device, c.index)).ToArray();
            }

            for (var i = 0; i < ordered.Count; i++)
            {
                var status = ordered[i].status;
                _device.Covers[i].MeasuredPower = status.ActivePower;
                _device.Covers[i].TotalImportedEnergy = status.ActiveEnergy?.Total;
                _device.Covers[i].ElectricalVoltage = status.Voltage;
                _device.Covers[i].ElectricalCurrent = status.Current;
                _device.Covers[i].ElectricalFrequency = status.Frequency;
                _device.Covers[i].PowerFactor = status.PowerFactor;
                _device.Covers[i].Temperature = status.Temperature?.TemperatureCelsius;
                _device.Covers[i].Source = status.Source;
                _device.Covers[i].LastDirection = status.LastDirection;
                _device.Covers[i].CurrentPosition = status.CurrentPosition;
                _device.Covers[i].ApiState = status.State;
                _device.Covers[i].IsCalibrating = status.HasPositionControl == false;
                _device.Covers[i].LastUpdated = DateTimeOffset.UtcNow;
            }
        }
        else
        {
            foreach (var (componentIndex, status) in coverData)
            {
                var cover = _device.Covers.FirstOrDefault(c => c.Index == componentIndex);
                if (cover == null) continue;

                if (status.ActivePower != null) cover.MeasuredPower = status.ActivePower;
                if (status.ActiveEnergy != null) cover.TotalImportedEnergy = status.ActiveEnergy.Total;
                if (status.Voltage != null) cover.ElectricalVoltage = status.Voltage;
                if (status.Current != null) cover.ElectricalCurrent = status.Current;
                if (status.Frequency != null) cover.ElectricalFrequency = status.Frequency;
                if (status.PowerFactor != null) cover.PowerFactor = status.PowerFactor;
                if (status.Temperature != null) cover.Temperature = status.Temperature.TemperatureCelsius;
                if (status.Source != null) cover.Source = status.Source;
                if (status.LastDirection != null) cover.LastDirection = status.LastDirection;
                if (status.CurrentPosition != null) cover.CurrentPosition = status.CurrentPosition;
                if (status.State != null) cover.ApiState = status.State;
                if (status.HasPositionControl != null) cover.IsCalibrating = status.HasPositionControl == false;
                cover.LastUpdated = DateTimeOffset.UtcNow;
            }
        }
    }

    private void UpdateInputs(List<(int index, ShellyInputStatus status)> inputData, bool isPartialUpdate)
    {
        if (inputData.Count == 0 && _device.Inputs.Length == 0)
            return;

        if (!isPartialUpdate)
        {
            var ordered = inputData.OrderBy(i => i.index).ToList();

            if (!HasSameIndices(_device.Inputs, ordered, static child => child.Index))
            {
                _device.Inputs = ordered.Select(i => new ShellyInput(i.index)).ToArray();
            }

            for (var i = 0; i < ordered.Count; i++)
            {
                var status = ordered[i].status;
                _device.Inputs[i].IsActive = status.IsActive;
                _device.Inputs[i].TotalCount = status.Counts?.Total;
                _device.Inputs[i].CountFrequency = status.Frequency;
                _device.Inputs[i].LastUpdated = DateTimeOffset.UtcNow;
            }
        }
        else
        {
            foreach (var (componentIndex, status) in inputData)
            {
                var input = _device.Inputs.FirstOrDefault(inp => inp.Index == componentIndex);
                if (input == null) continue;

                if (status.IsActive != null) input.IsActive = status.IsActive;
                if (status.Counts != null) input.TotalCount = status.Counts.Total;
                if (status.Frequency != null) input.CountFrequency = status.Frequency;
                input.LastUpdated = DateTimeOffset.UtcNow;
            }
        }
    }

    private void UpdateTemperatureSensors(List<(int index, ShellyTemperatureStatus status)> tempData, bool isPartialUpdate)
    {
        if (tempData.Count == 0 && _device.TemperatureSensors.Length == 0)
            return;

        if (!isPartialUpdate)
        {
            var ordered = tempData.OrderBy(t => t.index).ToList();

            if (!HasSameIndices(_device.TemperatureSensors, ordered, static child => child.Index))
            {
                _device.TemperatureSensors = ordered.Select(t => new ShellyTemperatureSensor(t.index)).ToArray();
            }

            for (var i = 0; i < ordered.Count; i++)
            {
                _device.TemperatureSensors[i].Temperature = ordered[i].status.TemperatureCelsius;
                _device.TemperatureSensors[i].LastUpdated = DateTimeOffset.UtcNow;
            }
        }
        else
        {
            foreach (var (componentIndex, status) in tempData)
            {
                var sensor = _device.TemperatureSensors.FirstOrDefault(s => s.Index == componentIndex);
                if (sensor == null) continue;

                if (status.TemperatureCelsius != null) sensor.Temperature = status.TemperatureCelsius;
                sensor.LastUpdated = DateTimeOffset.UtcNow;
            }
        }
    }

    private void UpdateEnergyMeter(ShellyEmStatus? emStatus, ShellyEmDataStatus? emDataStatus)
    {
        // Only em:0 creates the meter; the device pushes emdata:0 on its own once per minute.
        if (emStatus != null)
        {
            _device.EnergyMeter ??= new ShellyEnergyMeter();
            _device.EnergyMeter.UpdateFromStatus(emStatus);
        }

        if (emDataStatus != null)
            _device.EnergyMeter?.UpdateFromDataStatus(emDataStatus);
    }

    private void UpdateSysStatus(ShellySysStatus sysStatus)
    {
        if (sysStatus.Uptime != null)
            _device.Uptime = TimeSpan.FromSeconds(sysStatus.Uptime.Value);

        if (sysStatus.ConfigurationRevision is { } configurationRevision)
            _device.VirtualEnergyCounters.ObserveConfigurationRevision(configurationRevision);

        // Partial updates omit available_updates; a full status always contains it, possibly empty.
        if (sysStatus.AvailableUpdates != null)
            _device.AvailableSoftwareUpdate = sysStatus.AvailableUpdates.Stable?.Version;
    }
}
