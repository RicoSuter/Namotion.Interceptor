using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Namotion.Devices.Shelly.Authentication;

namespace Namotion.Devices.Shelly.Status;

/// <summary>
/// Reads the virtual number components published by the phase netted energy script (<c>Shelly.GetComponents</c>, paged)
/// and applies them to the energy meter.
/// Not thread-safe: callers hold the device's update lock, except for <see cref="ReadAsync"/>, which takes it itself.
/// </summary>
internal sealed class ShellyVirtualEnergyCounters
{
    internal const string ImportedComponentName = "TotalImportedEnergy";
    internal const string ExportedComponentName = "TotalExportedEnergy";

    private readonly ShellyDevice _device;
    private readonly Lock _updateLock;
    private readonly ILogger _logger;

    private bool _isRead;
    private bool _hasComponents;
    private int? _readConfigurationRevision;
    private int? _deviceConfigurationRevision;

    // Polling loop only: whether the last read failed, so the next failure is logged at debug.
    private bool _isReadFailing;

    public ShellyVirtualEnergyCounters(ShellyDevice device, Lock updateLock, ILogger logger)
    {
        _device = device;
        _updateLock = updateLock;
        _logger = logger;
    }

    /// <summary>
    /// Gets a value indicating whether the next poll reads the components: until a read succeeded, while both components exist,
    /// or when the device configuration revision differs from the one of the last read.
    /// </summary>
    // Gen2 devices always report sys.cfg_rev; without it, reads after the first success only happen after a reset.
    private bool IsReadRequired => !_isRead || _hasComponents || _readConfigurationRevision != _deviceConfigurationRevision;

    /// <summary>
    /// Reads the names and values of the virtual energy counters when the device has an energy meter and a read is required.
    /// A failed read is logged and never thrown, except on cancellation.
    /// </summary>
    public async Task ReadAsync(HttpClient client, ShellyAuthentication authentication, CancellationToken cancellationToken)
    {
        ShellyEnergyMeter? energyMeter;
        lock (_updateLock)
        {
            energyMeter = _device.EnergyMeter;
            if (energyMeter == null || !IsReadRequired)
                return;
        }

        try
        {
            var numbers = new List<ShellyVirtualNumber>();

            // The first page's revision is recorded: if the configuration changes while paging, the newer revision
            // observed in the next status differs from it and triggers another read.
            var (offset, total, configurationRevision) = await ReadVirtualNumbersPageAsync(client, authentication, 0, numbers, cancellationToken);
            while (offset < total)
            {
                var requestedOffset = offset;
                (offset, total, _) = await ReadVirtualNumbersPageAsync(client, authentication, offset, numbers, cancellationToken);

                // Requiring progress stops a device that ignores the offset parameter from repeating the same page forever.
                if (offset <= requestedOffset)
                    break;
            }

            lock (_updateLock)
            {
                // A status may have removed or replaced the meter meanwhile; the new one is read like a new meter.
                if (_device.EnergyMeter == energyMeter)
                    Apply(numbers, configurationRevision, energyMeter);
            }

            _isReadFailing = false;
        }
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            // Firmware without Shelly.GetComponents; reads wait for the next configuration change, so this is logged once per revision.
            _logger.LogWarning(exception, "Shelly device {HostAddress} does not support virtual components, retrying after the next configuration change", authentication.HostAddress);
            lock (_updateLock)
            {
                if (_device.EnergyMeter == energyMeter)
                    ApplyUnsupported(energyMeter);
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Only the first failure of a streak is a warning, so a persistent failure does not log one per poll.
            _logger.Log(_isReadFailing ? LogLevel.Debug : LogLevel.Warning, exception,
                "Shelly device {HostAddress} virtual components could not be read, retrying on next poll", authentication.HostAddress);
            _isReadFailing = true;
        }
    }

    private async Task<(int NextOffset, int Total, int? ConfigurationRevision)> ReadVirtualNumbersPageAsync(
        HttpClient client, ShellyAuthentication authentication, int offset, List<ShellyVirtualNumber> numbers,
        CancellationToken cancellationToken)
    {
        // The comma is escaped because the digest authentication requires it.
        using var response = await authentication.SendPollAsync(
            client,
            $"/rpc/Shelly.GetComponents?dynamic_only=true&include=%5B%22config%22%2C%22status%22%5D&offset={offset}",
            cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        return ReadVirtualNumbers(document.RootElement, numbers);
    }

    public void ObserveConfigurationRevision(int configurationRevision)
    {
        _deviceConfigurationRevision = configurationRevision;
    }

    /// <summary>
    /// Applies the components of a successful read. When both components exist, the meter takes their values.
    /// Otherwise it uses the per-phase sums, or clears its values when it used the script values before.
    /// </summary>
    private void Apply(IReadOnlyList<ShellyVirtualNumber> numbers, int? configurationRevision, ShellyEnergyMeter energyMeter)
    {
        decimal? importedValue = null;
        decimal? exportedValue = null;
        var hasImported = false;
        var hasExported = false;

        // The script uses the first component of each name and ignores duplicates, so the first match is the one it updates.
        foreach (var number in numbers)
        {
            if (number.Name == ImportedComponentName && !hasImported)
            {
                hasImported = true;
                importedValue = number.Value;
            }
            else if (number.Name == ExportedComponentName && !hasExported)
            {
                hasExported = true;
                exportedValue = number.Value;
            }
        }

        // The script always creates both components, so a single one is treated like none.
        _hasComponents = hasImported && hasExported;
        RecordRead(configurationRevision);

        if (!_hasComponents)
        {
            UseFallback(energyMeter);
            return;
        }

        // After a device reboot both components report 0 until the script publishes both again (the device counters can read
        // 0 at boot too, so they cannot confirm it). A single 0 is real (e.g. no netted export yet), unless the counter
        // already showed more, since the counters only grow.
        var isRebootReset = importedValue == 0 && exportedValue == 0;

        // A rejected or missing value keeps the current script value, or stays null when switching from the per-phase sums.
        var isScriptSource = energyMeter.IsTotalEnergyPhaseNetted == true;
        energyMeter.UseScriptValues(
            SelectValue(importedValue, energyMeter.TotalImportedEnergy, isRebootReset, isScriptSource),
            SelectValue(exportedValue, energyMeter.TotalExportedEnergy, isRebootReset, isScriptSource));
    }

    private static decimal? SelectValue(decimal? value, decimal? currentValue, bool isRebootReset, bool isScriptSource)
    {
        var isRejected = value == null || (value == 0 && (isRebootReset || (isScriptSource && currentValue > 0)));
        return isRejected ? (isScriptSource ? currentValue : null) : value;
    }

    /// <summary>
    /// Applies a read that failed because the device does not support Shelly.GetComponents: the meter uses the per-phase sums,
    /// or clears its values when it used the script values before, and reads wait for the next configuration revision change.
    /// </summary>
    private void ApplyUnsupported(ShellyEnergyMeter energyMeter)
    {
        _hasComponents = false;
        RecordRead(null);
        UseFallback(energyMeter);
    }

    public void Reset()
    {
        _isRead = false;
        _hasComponents = false;
        _readConfigurationRevision = null;
        _deviceConfigurationRevision = null;
    }

    private void RecordRead(int? configurationRevision)
    {
        _isRead = true;
        _readConfigurationRevision = configurationRevision ?? _deviceConfigurationRevision;
        _deviceConfigurationRevision ??= configurationRevision;
    }

    private static void UseFallback(ShellyEnergyMeter energyMeter)
    {
        // Switching from the script values to the per-phase sums would make the cumulative counters jump.
        if (energyMeter.HasUsedScriptValues)
            energyMeter.ClearTotalEnergy();
        else
            energyMeter.UsePhaseEnergy();
    }

    /// <summary>
    /// Reads the numeric <c>value</c> of a number component status, or <c>null</c> when it is missing or not a decimal number.
    /// </summary>
    private static decimal? ReadValue(JsonElement status)
    {
        return status.ValueKind == JsonValueKind.Object &&
            status.TryGetProperty("value", out var valueElement) &&
            valueElement.ValueKind == JsonValueKind.Number &&
            valueElement.TryGetDecimal(out var value)
                ? value
                : null;
    }

    /// <summary>
    /// Adds the number components of one Shelly.GetComponents page to <paramref name="numbers"/>, skipping malformed components.
    /// </summary>
    /// <returns>The offset of the next page, the total component count and the configuration revision.</returns>
    internal static (int NextOffset, int Total, int? ConfigurationRevision) ReadVirtualNumbers(JsonElement result, List<ShellyVirtualNumber> numbers)
    {
        if (result.ValueKind != JsonValueKind.Object)
            return (0, 0, null);

        var count = 0;
        if (result.TryGetProperty("components", out var components) && components.ValueKind == JsonValueKind.Array)
        {
            foreach (var component in components.EnumerateArray())
            {
                count++;
                if (component.ValueKind != JsonValueKind.Object ||
                    !component.TryGetProperty("key", out var keyElement) ||
                    keyElement.ValueKind != JsonValueKind.String)
                    continue;

                var (componentType, _) = ShellyStatusMapper.ParseComponentKey(keyElement.GetString()!);
                if (componentType != "number")
                    continue;

                var name = component.TryGetProperty("config", out var config) &&
                    config.ValueKind == JsonValueKind.Object &&
                    config.TryGetProperty("name", out var nameElement) &&
                    nameElement.ValueKind == JsonValueKind.String
                        ? nameElement.GetString()
                        : null;

                var value = component.TryGetProperty("status", out var status) ? ReadValue(status) : null;

                numbers.Add(new ShellyVirtualNumber(name, value));
            }
        }

        var offset = TryGetInt32(result, "offset") ?? 0;
        var nextOffset = offset + count;
        var total = count > 0 ? TryGetInt32(result, "total") ?? nextOffset : nextOffset;
        return (nextOffset, total, TryGetInt32(result, "cfg_rev"));
    }

    private static int? TryGetInt32(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var property) &&
            property.ValueKind == JsonValueKind.Number &&
            property.TryGetInt32(out var value)
                ? value
                : null;
    }
}
