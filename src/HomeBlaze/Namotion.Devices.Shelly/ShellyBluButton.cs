using System.ComponentModel;
using System.Reactive.Subjects;
using System.Security.Cryptography;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Abstractions.Inputs;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Attributes;
using ButtonStateValue = HomeBlaze.Abstractions.Inputs.ButtonState;

namespace Namotion.Devices.Shelly;

/// <summary>
/// A Shelly BLU button (Bluetooth LE, BTHome v2) whose broadcasts Shelly devices with the Bluetooth relay script
/// forward. A press, double and triple press is a <see cref="ButtonStateValue.Release"/> with press count 1 to 3, a long,
/// long double and long triple press a <see cref="ButtonStateValue.LongRelease"/> with 1 to 3, and a hold a
/// <see cref="ButtonStateValue.Down"/> that ends with a <see cref="ButtonStateValue.LongRelease"/> with press count 1 at
/// the hold release, at the next press, or 60 seconds after the hold press without a hold release.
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

    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ShellyBluButton> _logger;
    private readonly Subject<ButtonEvent> _events = new();

    // The WebSocket threads of several gateways and the hold timer call in concurrently. Guards the refresh of the
    // parsed configuration, the duplicate state, the hold timer, the state writes and the emission: an event emitted
    // after the lock is released could overtake the event of a later packet.
    private readonly Lock _lock = new();

    // Indexed by packet id: when that id was last accepted, or null.
    private readonly DateTimeOffset?[] _packetIdAcceptedAt = new DateTimeOffset?[256];

    // Replaced as a whole under _lock and read without it, so a reader sees a MAC address together with its key. Its
    // AesCcm is only used under _lock, so replacing it may dispose the previous one.
    private ParsedConfiguration? _configuration;

    private uint? _lastAcceptedCounter;
    private ITimer? _holdTimer;
    private int _holdGeneration;
    private bool _isDisposed;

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

    /// <summary>Gets why the configuration is invalid or why the last broadcast was dropped, or null; cleared by the next accepted broadcast.</summary>
    [State]
    public partial string? StatusMessage { get; internal set; }

    /// <inheritdoc />
    [Derived]
    public string? Title => !string.IsNullOrWhiteSpace(Name) ? Name :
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
                    _logger.LogDebug("Shelly BLU button {MacAddress} ignored a broadcast ({Status})", configuration.MacAddress, status);
                    return;
            }

            // Otherwise anyone could send presses for a button that encrypts.
            if (packet.Counter is null && configuration.Aes is not null)
            {
                Reject("Unencrypted broadcast while an encryption key is set, remove the key if encryption was turned off");
                return;
            }

            if (!IsNew(packet))
                return;

            Apply(packet, advertisement);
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
        var configuration = ParsedConfiguration.Create(macAddress, encryptionKey);
        if (_isDisposed)
        {
            // Nothing decrypts after Dispose, so a key parsed later (such as by a read of NormalizedMacAddress) is released at once.
            configuration.Aes?.Dispose();
        }

        _configuration?.Aes?.Dispose();
        Volatile.Write(ref _configuration, configuration);

        _lastAcceptedCounter = null;
        Array.Clear(_packetIdAcceptedAt);
        StatusMessage = configuration.ErrorMessage;
        return configuration;
    }

    // Called under _lock.
    private void Reject(string message)
    {
        _logger.LogDebug("Shelly BLU button {MacAddress} dropped a broadcast: {Message}", MacAddress, message);
        StatusMessage = message;
    }

    // Called under _lock, only for a packet that was decrypted and parsed, so a bad packet never blocks a good one.
    private bool IsNew(BTHomePacket packet)
    {
        if (packet.Counter is { } counter)
        {
            if (_lastAcceptedCounter is { } lastAcceptedCounter && counter <= lastAcceptedCounter)
            {
                if (counter < lastAcceptedCounter)
                    Reject("Counter older than the last accepted one, apply the configuration again if the button was reset");

                return false;
            }

            _lastAcceptedCounter = counter;
            return true;
        }

        if (packet.PacketId is { } packetId)
        {
            // A window rather than the last id, so copies that several gateways deliver out of order are dropped too.
            var now = _timeProvider.GetUtcNow();
            if (_packetIdAcceptedAt[packetId] is { } acceptedAt && now - acceptedAt < PacketIdWindow)
                return false;

            _packetIdAcceptedAt[packetId] = now;
        }

        return true;
    }

    // Called under _lock.
    private void Apply(BTHomePacket packet, ShellyBluetoothAdvertisement advertisement)
    {
        if (packet.BatteryPercent is { } batteryPercent)
            BatteryLevel = Math.Min(batteryPercent, (byte)100) / 100m;

        SignalStrength = advertisement.SignalStrength;
        LastGateway = advertisement.GatewayDevice.Title;
        LastUpdated = advertisement.ReceivedAt;
        StatusMessage = null;

        if (packet.ButtonEvents.Length > 1)
        {
            StatusMessage = "Devices with more than one button are not supported yet";
            return;
        }

        if (packet.ButtonEvents.Length == 1)
            ApplyButtonEvent(packet.ButtonEvents[0], advertisement.ReceivedAt);
    }

    // Called under _lock.
    private void ApplyButtonEvent(byte buttonEvent, DateTimeOffset timestamp)
    {
        switch (buttonEvent)
        {
            case 0x01 or 0x02 or 0x03:
                EndHoldIfOpen(timestamp);
                SetAndEmit(ButtonStateValue.Release, buttonEvent, timestamp);
                ResetToNone();
                break;
            case 0x04 or 0x05 or 0x06:
                EndHoldIfOpen(timestamp);
                SetAndEmit(ButtonStateValue.LongRelease, buttonEvent - 0x03, timestamp);
                ResetToNone();
                break;
            // Older BLU firmware sends 0xFE for the hold press.
            case 0x80 or 0xFE:
                if (!IsHeld)
                    SetAndEmit(ButtonStateValue.Down, null, timestamp);

                StartHoldTimer();
                break;
            case 0x81:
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
        _holdTimer?.Dispose();
        _holdTimer = null;
        _holdGeneration++;
        SetAndEmit(ButtonStateValue.LongRelease, 1, timestamp);
        ResetToNone();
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
            if (!_isDisposed && (int)state! == _holdGeneration && IsHeld)
                EndHold(_timeProvider.GetUtcNow());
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
            string? rawMacAddress, string? rawEncryptionKey, string? macAddress, byte[] macAddressBytes, AesCcm? aes, string? errorMessage)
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

        /// <summary>Gets the AES-CCM instance of the key, or null without a key.</summary>
        public AesCcm? Aes { get; }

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

            AesCcm? aes = null;
            if (!string.IsNullOrWhiteSpace(rawEncryptionKey))
            {
                var key = rawEncryptionKey.Trim();
                if (key.Length != BTHomeParser.KeyLength * 2 || !key.All(char.IsAsciiHexDigit))
                    return Invalid("Invalid encryption key, expected 32 hex characters");

                if (!AesCcm.IsSupported)
                    return Invalid("AES-CCM is not supported on this platform, so encrypted broadcasts cannot be read");

                aes = new AesCcm(Convert.FromHexString(key));
            }

            return new ParsedConfiguration(rawMacAddress, rawEncryptionKey, ShellyBluetoothAddress.Format(macAddressBytes), macAddressBytes, aes, null);

            ParsedConfiguration Invalid(string message) => new(rawMacAddress, rawEncryptionKey, null, [], null, message);
        }
    }
}
