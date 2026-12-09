using System.Diagnostics.CodeAnalysis;
using System.Reactive.Disposables;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;

namespace Namotion.Devices.Shelly.Bluetooth;

/// <summary>
/// The Bluetooth relay of a <see cref="ShellyDevice"/>: receives the broadcasts that the relay script forwards, keeps the
/// recent Bluetooth devices and delivers each broadcast to the observers and to the <see cref="ShellyBluButton"/> subjects.
/// </summary>
internal sealed class ShellyBluetoothRelay
{
    /// <summary>The event name of the Bluetooth relay script, see <c>Scripts/bluetooth-relay.js</c>.</summary>
    internal const string EventName = "homeblaze_bthome";

    private readonly ShellyDevice _device;
    private readonly ILogger _logger;
    private readonly ShellyRecentBluetoothDevices _recentDevices = new();

    // Replaced as a whole under the lock and read without it, so publishing never blocks a subscribe.
    private readonly Lock _advertisementObserversLock = new();
    private IObserver<ShellyBluetoothAdvertisement>[] _advertisementObservers = [];

    // The WebSocket receive loop only; ExecuteAsync runs one at a time.
    private bool _isBluetoothDeliveryFailing;

    // Replaced as a whole, so a reader sees a list with the structure version it was built at.
    private BluButtonList? _bluButtons;

    public ShellyBluetoothRelay(ShellyDevice device, ILogger logger)
    {
        _device = device;
        _logger = logger;
    }


    /// <summary>
    /// Subscribes to every Bluetooth broadcast that this device relays, published on the thread of its WebSocket. An
    /// observer must not block. An observer that throws does not keep the broadcast from the others. The sequence never
    /// completes. A broadcast that is being delivered while the subscription is disposed may still arrive once.
    /// </summary>
    public IDisposable Subscribe(IObserver<ShellyBluetoothAdvertisement> observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        lock (_advertisementObserversLock)
        {
            _advertisementObservers = [.. _advertisementObservers, observer];
        }

        return Disposable.Create(() =>
        {
            lock (_advertisementObserversLock)
            {
                var index = Array.IndexOf(_advertisementObservers, observer);
                if (index >= 0)
                    _advertisementObservers = [.. _advertisementObservers[..index], .. _advertisementObservers[(index + 1)..]];
            }
        });
    }

    /// <summary>
    /// Gets the Bluetooth devices this device relayed in the last 10 minutes, at most 32.
    /// </summary>
    public IReadOnlyList<ShellyRecentBluetoothDevice> GetRecentDevices() =>
        _recentDevices.GetSnapshot(_device.TimeProvider.GetUtcNow());

    /// <summary>
    /// Gets the <see cref="ShellyBluButton"/> subjects in the registry of this device's context, rebuilt only after a
    /// structural change of the registry, or none without a registry.
    /// </summary>
    public ShellyBluButton[] GetBluButtons()
    {
        var registry = ((IInterceptorSubject)_device).Context.TryGetService<ISubjectRegistry>();
        if (registry is null)
            return [];

        var structureVersion = registry.StructureVersion;
        var cached = Volatile.Read(ref _bluButtons);
        if (cached is not null && cached.StructureVersion == structureVersion)
            return cached.Buttons;

        var buttons = registry.KnownSubjects.Keys.OfType<ShellyBluButton>().ToArray();

        // While a structural change is in progress (an odd version), the list may miss part of it, so it is not kept.
        if ((structureVersion & 1) == 0)
            Volatile.Write(ref _bluButtons, new BluButtonList(structureVersion, buttons));

        return buttons;
    }

    /// <summary>
    /// Applies the data of a <see cref="EventName"/> event: records the sender among the recent Bluetooth devices,
    /// publishes the broadcast and routes it to the <see cref="ShellyBluButton"/> subjects in the registry with its MAC
    /// address. Malformed data is logged at debug and dropped.
    /// </summary>
    public void Receive(JsonElement data)
    {
        if (!TryReadBluetoothAdvertisement(data, out var advertisement))
        {
            if (_logger.IsEnabled(LogLevel.Debug))
                _logger.LogDebug("Shelly device {HostAddress} sent a malformed Bluetooth event: {Data}", _device.HostAddress, data.GetRawText());

            return;
        }

        _recentDevices.Record(advertisement);
        DeliverBluetoothAdvertisement(advertisement);
    }

    private bool TryReadBluetoothAdvertisement(JsonElement data, [NotNullWhen(true)] out ShellyBluetoothAdvertisement? advertisement)
    {
        advertisement = null;
        if (data.ValueKind != JsonValueKind.Object ||
            !data.TryGetProperty("addr", out var address) || address.ValueKind != JsonValueKind.String ||
            !data.TryGetProperty("rssi", out var rssi) || rssi.ValueKind != JsonValueKind.Number || !rssi.TryGetInt32(out var signalStrength) ||
            !data.TryGetProperty("data", out var serviceData) || serviceData.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        // Validated here so that the constructor, which normalizes, cannot throw.
        var macAddress = address.GetString()!;
        Span<byte> addressBytes = stackalloc byte[ShellyBluetoothAddress.ByteLength];
        if (!ShellyBluetoothAddress.TryParse(macAddress, addressBytes) ||
            !serviceData.TryGetBytesFromBase64(out var serviceDataBytes))
        {
            return false;
        }

        var name = data.TryGetProperty("name", out var nameElement) && nameElement.ValueKind == JsonValueKind.String
            ? nameElement.GetString()
            : null;

        advertisement = new ShellyBluetoothAdvertisement(macAddress, signalStrength, name, serviceDataBytes, _device, _device.TimeProvider.GetUtcNow());
        return true;
    }

    private void DeliverBluetoothAdvertisement(ShellyBluetoothAdvertisement advertisement)
    {
        Exception? failure = null;
        foreach (var observer in Volatile.Read(ref _advertisementObservers))
        {
            try
            {
                observer.OnNext(advertisement);
            }
            catch (Exception exception)
            {
                failure ??= exception;
            }
        }

        foreach (var button in GetBluButtons())
        {
            try
            {
                // The parsed MAC address follows a reconfigured button, which changes no structure.
                if (button.NormalizedMacAddress == advertisement.MacAddress)
                    button.ReceiveAdvertisement(advertisement);
            }
            catch (Exception exception)
            {
                failure ??= exception;
            }
        }

        ReportBluetoothDelivery(advertisement, failure);
    }

    // The WebSocket receive loop only; ExecuteAsync runs one at a time. Only the first failure of a streak is a warning, so a
    // broken receiver does not log one per broadcast.
    private void ReportBluetoothDelivery(ShellyBluetoothAdvertisement advertisement, Exception? failure)
    {
        if (failure is null)
        {
            _isBluetoothDeliveryFailing = false;
            return;
        }

        _logger.Log(_isBluetoothDeliveryFailing ? LogLevel.Debug : LogLevel.Warning, failure,
            "Shelly device {HostAddress} could not deliver a Bluetooth broadcast of {MacAddress}", _device.HostAddress, advertisement.MacAddress);
        _isBluetoothDeliveryFailing = true;
    }

    private sealed record BluButtonList(long StructureVersion, ShellyBluButton[] Buttons);
}
