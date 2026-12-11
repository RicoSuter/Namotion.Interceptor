using System.ComponentModel;
using System.Reactive.Subjects;
using System.Security.Cryptography;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Abstractions.Inputs;
using Microsoft.Extensions.Logging;
using Namotion.Devices.Shelly.Bluetooth;
using Namotion.Devices.Shelly.Bluetooth.BTHome;
using Namotion.Interceptor.Attributes;
using ButtonStateValue = HomeBlaze.Abstractions.Inputs.ButtonState;

namespace Namotion.Devices.Shelly;

/// <summary>
/// A Shelly BLU button (Bluetooth LE, BTHome v2) whose broadcasts Shelly devices with the Bluetooth relay script
/// forward. A press, double and triple press is a <see cref="ButtonStateValue.Release"/> with press count 1 to 3, a long,
/// long double and long triple press a <see cref="ButtonStateValue.LongRelease"/> with 1 to 3, and a hold a
/// <see cref="ButtonStateValue.Down"/> that ends with a <see cref="ButtonStateValue.LongRelease"/> with press count 1 at
/// the hold release, at the next press, or 60 seconds after the last hold press without a hold release. A hold release
/// after such a timeout, with no other button event since, is ignored, and so is a hold press in an encrypted broadcast
/// that arrives after a later one, so that a late copy cannot open a hold after its release.
/// </summary>
[Category("Switches")]
[Description("Shelly BLU button (Bluetooth LE) whose broadcasts Shelly devices with the Bluetooth relay forward")]
[DisplayName("Shelly BLU button")]
[SubjectIcon("RadioButtonChecked")]
[InterceptorSubject]
public partial class ShellyBluButton :
    IConfigurable,
    IMultiPressButtonDevice,
    IObservable<ButtonEvent>,
    IBatteryState,
    ITitleProvider,
    IIconProvider,
    ILastUpdatedProvider,
    IDisposable
{
    internal static readonly TimeSpan HoldTimeout = TimeSpan.FromSeconds(60);

    internal static readonly TimeSpan PacketIdWindow = TimeSpan.FromSeconds(60);

    // How far below the last accepted counter a counter that was never accepted is still accepted, for the copies a
    // slower gateway delivers late.
    internal const int CounterWindow = 32;

    private const byte HoldPress = 0x80;

    // Older BLU firmware sends this for the hold press.
    private const byte LegacyHoldPress = 0xFE;

    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ShellyBluButton> _logger;
    private readonly Subject<ButtonEvent> _events = new();

    // The WebSocket threads of several gateways and the hold timer call in concurrently. Guards the refresh of the
    // parsed configuration, the duplicate state, the hold timer, the state writes and the emission: an event emitted
    // after the lock is released could overtake the event of a later packet.
    private readonly Lock _lock = new();

    // Indexed by packet id: the TimeProvider timestamp when that id was last accepted, or 0 when never.
    private readonly long[] _packetIdAcceptedAt = new long[256];

    // Replaced as a whole under _lock and read without it, so a reader sees a MAC address together with its key. Its
    // AesCcmCipher is only used under _lock, so replacing it may dispose the previous one.
    private ParsedConfiguration? _configuration;

    private uint? _lastAcceptedCounter;

    // Bit i is set when the counter i below _lastAcceptedCounter was accepted. Whether a counter was ever accepted, not
    // when, so that a recorded packet cannot be replayed once a time window passed.
    private ulong _acceptedCounters;

    private ITimer? _holdTimer;
    private int _holdGeneration;
    private bool _isHoldEndedByTimeout;
    private bool _isDisposed;

    /// <summary>Gets or sets the display name; the title shows the MAC address while it is empty.</summary>
    [Configuration]
    public partial string Name { get; set; }

    /// <summary>
    /// The MAC address of the button, six hex bytes in any case with colons, hyphens or no separators, such as
    /// <c>7C:C6:B6:12:34:56</c>.
    /// </summary>
    [Configuration]
    public partial string? MacAddress { get; set; }

    /// <summary>
    /// The encryption key of the button as 32 hex characters, or null when the button sends unencrypted broadcasts.
    /// </summary>
    [Configuration(IsSecret = true)]
    public partial string? EncryptionKey { get; set; }

    /// <inheritdoc />
    [State]
    public partial ButtonState? ButtonState { get; internal set; }

    /// <inheritdoc />
    [State]
    public partial int? PressCount { get; internal set; }

    /// <inheritdoc />
    [State]
    public partial decimal? BatteryLevel { get; internal set; }

    /// <summary>Gets the signal strength of the last accepted broadcast at the gateway that delivered it, in dBm.</summary>
    [State]
    public partial int? SignalStrength { get; internal set; }

    /// <summary>Gets the title of the Shelly device that delivered the last accepted broadcast.</summary>
    [State]
    public partial string? LastGateway { get; internal set; }

    /// <summary>Gets when HomeBlaze received the last accepted broadcast.</summary>
    [State(Position = 950)]
    public partial DateTimeOffset? LastUpdated { get; internal set; }

    /// <summary>
    /// Gets why the configuration is invalid or why the last broadcast was dropped, or null. Cleared by the next accepted
    /// broadcast, and cleared or replaced when the configuration is applied or changes.
    /// </summary>
    [State]
    public partial string? StatusMessage { get; internal set; }

    /// <inheritdoc />
    [Derived]
    public string? Title => !string.IsNullOrWhiteSpace(Name) ? Name :
        ShellyBluetoothAddress.TryNormalize(MacAddress, out var macAddress) ? $"BLU button {macAddress}" :
        !string.IsNullOrWhiteSpace(MacAddress) ? $"BLU button {MacAddress}" : "Shelly BLU button";

    /// <inheritdoc />
    [Derived]
    public string IconName => ButtonState is null or ButtonStateValue.None ? "RadioButtonUnchecked" : "RadioButtonChecked";

    /// <inheritdoc />
    [Derived]
    public string? IconColor => StatusMessage is null ? null : "Warning";

    /// <summary>Gets the configured MAC address in upper case with colons, or null while it is missing or invalid.</summary>
    internal string? NormalizedMacAddress => GetConfiguration().MacAddress;

    public ShellyBluButton(TimeProvider timeProvider, ILogger<ShellyBluButton> logger)
    {
        _timeProvider = timeProvider;
        _logger = logger;

        Name = string.Empty;
        MacAddress = null;
        EncryptionKey = null;

        ButtonState = ButtonStateValue.None;
        PressCount = null;
        BatteryLevel = null;
        SignalStrength = null;
        LastGateway = null;
        LastUpdated = null;
        StatusMessage = null;
    }

    /// <inheritdoc />
    public IDisposable Subscribe(IObserver<ButtonEvent> observer) => _events.Subscribe(observer);

    /// <summary>
    /// Applies a broadcast: ignores one from another MAC address, decrypts and parses it, drops a duplicate, then
    /// updates the state and publishes the button events. Safe to call from several threads.
    /// </summary>
    public void ReceiveAdvertisement(ShellyBluetoothAdvertisement advertisement)
    {
        ArgumentNullException.ThrowIfNull(advertisement);
        lock (_lock)
        {
            if (_isDisposed)
                return;

            var configuration = GetConfigurationLocked();
            if (configuration.MacAddress != advertisement.MacAddress)
                return;

            var status = BTHomeParser.TryParse(advertisement.ServiceData.Span, configuration.MacAddressBytes, configuration.Aes, out var packet);
            switch (status)
            {
                case BTHomeParseStatus.Parsed:
                    break;
                case BTHomeParseStatus.EncryptedWithoutKey:
                    Reject("Encrypted, set the encryption key");
                    return;
                case BTHomeParseStatus.DecryptionFailed:
                    Reject("Decryption failed, check the encryption key");
                    return;
                default:
                    if (_logger.IsEnabled(LogLevel.Debug))
                        _logger.LogDebug("Shelly BLU button {MacAddress} ignored a broadcast ({Status})", configuration.MacAddress, status);

                    return;
            }

            // Otherwise anyone could send presses for a button that encrypts.
            if (packet.Counter is null && configuration.Aes is not null)
            {
                Reject("Unencrypted broadcast while an encryption key is set, remove the key if encryption was turned off");
                return;
            }

            if (!IsNew(packet, out var isLate))
                return;

            Apply(packet, advertisement, isLate);
        }
    }

    /// <inheritdoc />
    public Task ApplyConfigurationAsync(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            // Also without a change, so the first broadcast after a reset of the button is accepted again.
            ApplyConfigurationLocked(MacAddress, EncryptionKey);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_lock)
        {
            if (_isDisposed)
                return;

            _isDisposed = true;
            _holdTimer?.Dispose();
            _holdTimer = null;
            _configuration?.Aes?.Dispose();
            _events.OnCompleted();
            _events.Dispose();
        }
    }

    private ParsedConfiguration GetConfiguration()
    {
        var configuration = Volatile.Read(ref _configuration);
        if (configuration is not null && configuration.Matches(MacAddress, EncryptionKey))
            return configuration;

        lock (_lock)
        {
            return GetConfigurationLocked();
        }
    }

    // Called under _lock.
    private ParsedConfiguration GetConfigurationLocked()
    {
        var macAddress = MacAddress;
        var encryptionKey = EncryptionKey;
        var configuration = _configuration;
        return configuration is not null && configuration.Matches(macAddress, encryptionKey)
            ? configuration
            : ApplyConfigurationLocked(macAddress, encryptionKey);
    }

    // Called under _lock.
    private ParsedConfiguration ApplyConfigurationLocked(string? macAddress, string? encryptionKey)
    {
        var previousConfiguration = _configuration;
        var configuration = ParsedConfiguration.Create(macAddress, encryptionKey);
        if (_isDisposed)
        {
            // Nothing decrypts after Dispose, so a key parsed later (such as by a read of NormalizedMacAddress) is released at once.
            configuration.Aes?.Dispose();
        }

        previousConfiguration?.Aes?.Dispose();
        Volatile.Write(ref _configuration, configuration);

        if (previousConfiguration is not null && !previousConfiguration.Matches(macAddress, encryptionKey))
            EndHoldSilently();

        _lastAcceptedCounter = null;
        _acceptedCounters = 0;
        Array.Clear(_packetIdAcceptedAt);
        StatusMessage = configuration.ErrorMessage;
        return configuration;
    }

    // Called under _lock.
    private void Reject(string message)
    {
        if (_logger.IsEnabled(LogLevel.Debug))
            _logger.LogDebug("Shelly BLU button {MacAddress} dropped a broadcast: {Message}", _configuration?.MacAddress ?? MacAddress, message);

        StatusMessage = message;
    }

    // Called under _lock, only for a packet that was decrypted and parsed, so a bad packet never blocks a good one.
    private bool IsNew(BTHomePacket packet, out bool isLate)
    {
        isLate = false;
        if (packet.Counter is { } counter)
        {
            if (_lastAcceptedCounter is not { } lastAcceptedCounter)
            {
                _lastAcceptedCounter = counter;
                _acceptedCounters = 1;
                return true;
            }

            if (counter > lastAcceptedCounter)
            {
                var advance = counter - lastAcceptedCounter;
                _acceptedCounters = advance >= 64 ? 1 : (_acceptedCounters << (int)advance) | 1;
                _lastAcceptedCounter = counter;
                return true;
            }

            var distance = lastAcceptedCounter - counter;
            if (distance > CounterWindow)
            {
                Reject("Counter older than the last accepted one, apply the configuration again if the button was reset");
                return false;
            }

            var bit = 1UL << (int)distance;
            if ((_acceptedCounters & bit) != 0)
                return false;

            _acceptedCounters |= bit;
            isLate = true;
            return true;
        }

        if (packet.PacketId is { } packetId)
        {
            // A window rather than the last id, so copies that several gateways deliver out of order are dropped too.
            var now = _timeProvider.GetTimestamp();
            var acceptedAt = _packetIdAcceptedAt[packetId];
            if (acceptedAt != 0 && _timeProvider.GetElapsedTime(acceptedAt, now) < PacketIdWindow)
                return false;

            _packetIdAcceptedAt[packetId] = now;
        }

        return true;
    }

    // Called under _lock.
    private void Apply(BTHomePacket packet, ShellyBluetoothAdvertisement advertisement, bool isLate)
    {
        if (packet.BatteryPercent is { } batteryPercent)
            BatteryLevel = Math.Min(batteryPercent, (byte)100) / 100m;

        SignalStrength = advertisement.SignalStrength;
        LastGateway = advertisement.GatewayDevice.Title;
        LastUpdated = advertisement.ReceivedAt;
        StatusMessage = packet.ButtonEvents.Length > 1 ? "Devices with more than one button are not supported yet" : null;

        if (packet.ButtonEvents.Length != 1)
            return;

        var buttonEvent = packet.ButtonEvents[0];
        if (isLate && buttonEvent is HoldPress or LegacyHoldPress)
            return;

        ApplyButtonEvent(buttonEvent, advertisement.ReceivedAt);
    }

    // Called under _lock.
    private void ApplyButtonEvent(byte buttonEvent, DateTimeOffset timestamp)
    {
        switch (buttonEvent)
        {
            case 0x01 or 0x02 or 0x03:
                _isHoldEndedByTimeout = false;
                EndHoldIfOpen(timestamp);
                SetAndEmit(ButtonStateValue.Release, buttonEvent, timestamp);
                ResetToNone();
                break;
            case 0x04 or 0x05 or 0x06:
                _isHoldEndedByTimeout = false;
                EndHoldIfOpen(timestamp);
                SetAndEmit(ButtonStateValue.LongRelease, buttonEvent - 0x03, timestamp);
                ResetToNone();
                break;
            case HoldPress or LegacyHoldPress:
                _isHoldEndedByTimeout = false;
                // Armed before the Down is published, so a throwing subscriber cannot leave the button held.
                StartHoldTimer();
                if (!IsHeld)
                    SetAndEmit(ButtonStateValue.Down, null, timestamp);

                break;
            case 0x81:
                if (_isHoldEndedByTimeout)
                {
                    // The timeout already published this hold's LongRelease.
                    _isHoldEndedByTimeout = false;
                    break;
                }

                // Also without an open hold: its hold press may have been lost.
                EndHold(timestamp);
                break;
        }
    }

    private bool IsHeld => ButtonState == ButtonStateValue.Down;

    // Called under _lock.
    private void EndHoldIfOpen(DateTimeOffset timestamp)
    {
        if (IsHeld)
            EndHold(timestamp);
    }

    // Called under _lock.
    private void EndHold(DateTimeOffset timestamp)
    {
        StopHoldTimer();
        try
        {
            SetAndEmit(ButtonStateValue.LongRelease, 1, timestamp);
        }
        finally
        {
            ResetToNone();
        }
    }

    // Called under _lock.
    private void EndHoldSilently()
    {
        StopHoldTimer();
        _isHoldEndedByTimeout = false;
        if (IsHeld)
            ResetToNone();
    }

    // Called under _lock.
    private void StopHoldTimer()
    {
        _holdTimer?.Dispose();
        _holdTimer = null;
        _holdGeneration++;
    }

    // Called under _lock.
    private void StartHoldTimer()
    {
        _holdTimer?.Dispose();
        var generation = ++_holdGeneration;
        _holdTimer = _timeProvider.CreateTimer(OnHoldTimeout, generation, HoldTimeout, Timeout.InfiniteTimeSpan);
    }

    private void OnHoldTimeout(object? state)
    {
        lock (_lock)
        {
            if (_isDisposed || (int)state! != _holdGeneration || !IsHeld)
                return;

            _isHoldEndedByTimeout = true;
            try
            {
                EndHold(_timeProvider.GetUtcNow());
            }
            catch (Exception exception)
            {
                // An exception thrown on the timer thread would end the process.
                _logger.LogWarning(exception, "Shelly BLU button {MacAddress} failed to publish the end of a hold", _configuration?.MacAddress ?? MacAddress);
            }
        }
    }

    // Called under _lock. The count is set before the state, so that a reader of the Release or LongRelease state sees its count.
    private void SetAndEmit(ButtonState buttonState, int? pressCount, DateTimeOffset timestamp)
    {
        PressCount = pressCount;
        ButtonState = buttonState;
        _events.OnNext(new ButtonEvent
        {
            Button = this,
            ButtonState = buttonState,
            PressCount = pressCount ?? 1,
            Timestamp = timestamp,
            DeviceId = _configuration?.MacAddress ?? string.Empty
        });
    }

    // Called under _lock.
    private void ResetToNone()
    {
        PressCount = null;
        ButtonState = ButtonStateValue.None;
    }

    /// <summary>
    /// The configuration as last read: the raw values it was read from, the normalized MAC address and the key.
    /// </summary>
    private sealed class ParsedConfiguration
    {
        private readonly string? _rawMacAddress;
        private readonly string? _rawEncryptionKey;

        private ParsedConfiguration(
            string? rawMacAddress, string? rawEncryptionKey, string? macAddress, byte[] macAddressBytes, AesCcmCipher? aes, string? errorMessage)
        {
            _rawMacAddress = rawMacAddress;
            _rawEncryptionKey = rawEncryptionKey;
            MacAddress = macAddress;
            MacAddressBytes = macAddressBytes;
            Aes = aes;
            ErrorMessage = errorMessage;
        }

        /// <summary>Gets the MAC address in upper case with colons, or null when the configuration is invalid.</summary>
        public string? MacAddress { get; }

        /// <summary>Gets the six bytes of the MAC address, empty when the configuration is invalid.</summary>
        public byte[] MacAddressBytes { get; }

        /// <summary>Gets the AES-CCM cipher of the key, or null without a key.</summary>
        public AesCcmCipher? Aes { get; }

        /// <summary>Gets why the configuration is invalid, or null.</summary>
        public string? ErrorMessage { get; }

        public bool Matches(string? rawMacAddress, string? rawEncryptionKey) =>
            _rawMacAddress == rawMacAddress && _rawEncryptionKey == rawEncryptionKey;

        public static ParsedConfiguration Create(string? rawMacAddress, string? rawEncryptionKey)
        {
            if (string.IsNullOrWhiteSpace(rawMacAddress))
                return Invalid("No MAC address configured");

            var macAddressBytes = new byte[ShellyBluetoothAddress.ByteLength];
            if (!ShellyBluetoothAddress.TryParse(rawMacAddress, macAddressBytes))
                return Invalid("Invalid MAC address, expected six hex bytes such as 7C:C6:B6:12:34:56");

            AesCcmCipher? aes = null;
            if (!string.IsNullOrWhiteSpace(rawEncryptionKey))
            {
                var key = rawEncryptionKey.Trim();
                if (key.Length != BTHomeParser.KeyLength * 2 || !key.All(char.IsAsciiHexDigit))
                    return Invalid("Invalid encryption key, expected 32 hex characters");

                Span<byte> keyBytes = stackalloc byte[BTHomeParser.KeyLength];
                try
                {
                    Convert.FromHexString(key, keyBytes, out _, out _);
                    aes = new AesCcmCipher(keyBytes);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(keyBytes);
                }
            }

            return new ParsedConfiguration(rawMacAddress, rawEncryptionKey, ShellyBluetoothAddress.Format(macAddressBytes), macAddressBytes, aes, null);

            ParsedConfiguration Invalid(string message) => new(rawMacAddress, rawEncryptionKey, null, [], null, message);
        }
    }
}
