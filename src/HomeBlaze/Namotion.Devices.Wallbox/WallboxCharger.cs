using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Devices;
using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Abstractions.Networking;
using HomeBlaze.Abstractions.Sensors;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Devices.Wallbox.Model;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;

namespace Namotion.Devices.Wallbox;

[Category("Energy")]
[Description("Wallbox EV charger (Pulsar, Commander, Quasar) via cloud API")]
[DisplayName("Wallbox charger")]
[SubjectIcon("EvStation")]
[InterceptorSubject]
public partial class WallboxCharger : BackgroundService,
    IVehicleCharger,
    IVehicleChargerCurrentLimitState,
    IVehicleChargerCurrentLimitController,
    IConnectionState,
    ISoftwareState,
    IDeviceInfo,
    IPowerSensor,
    IConfigurable,
    IMonitoredService,
    ITitleProvider,
    IIconProvider,
    ILastUpdatedProvider
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<WallboxCharger> _logger;
    private readonly SemaphoreSlim _configChangedSignal = new(0, 1);

    // Held by a command with its status read and by a poll while they read the status, which they queue as a write before they release it,
    // so that no status that was requested before a command is applied after it. Its holder writes nothing and runs on the thread pool: a
    // change observer runs on the writing thread and may wait for a command, also while it blocks its synchronization context.
    private readonly SemaphoreSlim _requestLock = new(1, 1);

    // Applies every write of the state, one after the other and outside of any lock. The methods and fields marked as state writes run or are
    // touched only there.
    private readonly StateWriteQueue _stateWrites;

    // The serial number with the count of its changes, so that a status that was requested for a former number has an earlier count and is
    // dropped. The requests read it instead of SerialNumber, which takes the lock of the subject that a caller can hold while it waits for a
    // command.
    private volatile ConfiguredCharger _configuredCharger = new(0, string.Empty);

    private volatile WallboxClient? _client;
    private DateTimeOffset _lastSessionsRetrieval = DateTimeOffset.MinValue;
    private readonly Dictionary<int, decimal> _yearlySessionEnergy = new();

    // The charger that the sessions belong to. Only used by the polling loop, like the energy per year.
    private string? _sessionsSerialNumber;

    // State writes only.
    private SessionEnergy? _sessionEnergy;

    // The charger that the values come from, or null without a status. Written by the state writes only.
    private volatile ConfiguredCharger? _answeredCharger;

    // Configuration

    [Configuration]
    public partial string Name { get; set; }

    [Configuration]
    public partial string Email { get; set; }

    [Configuration(IsSecret = true)]
    public partial string Password { get; set; }

    [Configuration]
    public partial string SerialNumber { get; set; }

    [Configuration]
    public partial TimeSpan PollingInterval { get; set; }

    [Configuration]
    public partial TimeSpan RetryInterval { get; set; }

    // Charging state

    [State(IsDiscrete = true, Position = 1)]
    public partial WallboxChargerStatus ChargerStatus { get; internal set; }

    [State(IsDiscrete = true, Position = 2)]
    public partial bool? IsPluggedIn { get; internal set; }

    [State(IsDiscrete = true, Position = 3)]
    public partial bool? IsCharging { get; internal set; }

    [State(Unit = StateUnit.Watt, Position = 4)]
    [Category("Charging")]
    public partial decimal? ChargingPower { get; internal set; }

    // Workaround: Pulsar MAX firmware always returns charging_speed=0.
    // Derived from power and the phases of the installation assuming 230V nominal (EU/Type 2 markets), so a third too low
    // for a vehicle that charges on one phase at a three-phase charger.
    [State(Unit = StateUnit.Ampere, IsEstimated = true, Position = 5)]
    [Category("Charging")]
    public partial decimal? ChargingCurrent { get; internal set; }

    // The cloud does not report it. Never changes, so there is nothing to record.
    [Derived]
    [State(Unit = StateUnit.Ampere, Position = 6, IsHistorized = false)]
    [Category("Charging")]
    public decimal? MinimumAvailableChargingCurrent => 6m;

    // max_available_power from the API is actually the hardware max current in amps
    [State(Unit = StateUnit.Ampere, Position = 7)]
    [Category("Charging")]
    public partial decimal? MaximumAvailableChargingCurrent { get; internal set; }

    [State(Unit = StateUnit.Ampere, Position = 8)]
    [Category("Charging")]
    public partial decimal? ChargingCurrentLimit { get; internal set; }

    [State(Unit = StateUnit.Watt, Position = 9)]
    [Category("Charging")]
    public partial decimal? MaximumChargingPower { get; internal set; }

    [State(IsDiscrete = true, Position = 10)]
    [Category("Lock")]
    public partial bool? IsLocked { get; internal set; }

    // The cloud does not report it: current_mode is 3 at three-phase chargers also without a vehicle, so it describes the installation.
    [Derived]
    [State(Position = 12, IsHistorized = false)]
    [Category("Charging")]
    public int? ChargingPhases => null;

    // IVehicleChargerState (ChargeLevel delegated to Session, IsPaused and ControlStatus below)

    [Derived]
    [State(Unit = StateUnit.Percent, Position = 11)]
    [Category("Charging")]
    public decimal? ChargeLevel => Session.ChargeLevel;

    // Energy

    [State(Unit = StateUnit.WattHour, IsCumulative = true, Position = 13)]
    [Category("Energy")]
    public partial decimal? TotalConsumedEnergy { get; internal set; }

    [State(Position = 14)]
    [Category("Energy")]
    public partial decimal? EnergyPrice { get; internal set; }

    [State(Position = 15)]
    [Category("Energy")]
    public partial string? Currency { get; internal set; }

    // Eco-Smart

    [State(IsDiscrete = true, Position = 16)]
    [Category("Energy")]
    public partial bool? IsEcoSmartEnabled { get; internal set; }

    [State(IsDiscrete = true, Position = 17)]
    [Category("Energy")]
    public partial WallboxEcoSmartMode? EcoSmartMode { get; internal set; }

    // Control

    [Derived]
    [State("Paused", IsDiscrete = true, Position = 18)]
    [Category("Charging")]
    public bool? IsPaused => !IsConnected ? null : ChargerStatus switch
    {
        WallboxChargerStatus.Paused => true,

        // These hide whether charging is also paused.
        WallboxChargerStatus.Unknown or WallboxChargerStatus.Disconnected or WallboxChargerStatus.Error or WallboxChargerStatus.Updating
            or WallboxChargerStatus.Locked or WallboxChargerStatus.LockedCarConnected => null,
        _ => false
    };

    [Derived]
    [State(IsDiscrete = true, Position = 19)]
    [Category("Charging")]
    public VehicleChargerControlStatus? ControlStatus => !IsConnected ? null : ChargerStatus switch
    {
        WallboxChargerStatus.Unknown or WallboxChargerStatus.Disconnected => null,

        // Without its energy meter (MID) the charger does not charge.
        WallboxChargerStatus.Error or WallboxChargerStatus.WaitingMidFailed or WallboxChargerStatus.WaitingMidSafetyMarginExceeded =>
            VehicleChargerControlStatus.Error,
        WallboxChargerStatus.Updating => VehicleChargerControlStatus.Updating,
        WallboxChargerStatus.Locked or WallboxChargerStatus.LockedCarConnected => VehicleChargerControlStatus.Locked,
        _ when IsLocked == true => VehicleChargerControlStatus.Locked,
        WallboxChargerStatus.Scheduled or WallboxChargerStatus.WaitingInQueueByEcoSmart => VehicleChargerControlStatus.SelfControlled,
        _ when IsEcoSmartEnabled == true => VehicleChargerControlStatus.SelfControlled,
        WallboxChargerStatus.WaitingInQueueByPowerSharing or WallboxChargerStatus.WaitingInQueueByPowerBoost =>
            VehicleChargerControlStatus.WaitingForPower,
        _ => VehicleChargerControlStatus.Available
    };

    // IDeviceInfo

    [Derived]
    [State(Position = 20)]
    public string Manufacturer => "Wallbox";

    [State(Position = 21)]
    public partial string? Model { get; internal set; }

    [State(Position = 22)]
    public partial string? ProductCode { get; internal set; }

    [State(Position = 23)]
    public partial string? HardwareRevision { get; internal set; }

    // ISoftwareState

    [State(Position = 25)]
    public partial string? SoftwareVersion { get; internal set; }

    [State(Position = 26)]
    public partial string? AvailableSoftwareUpdate { get; internal set; }

    // Connection & service status

    [State(IsDiscrete = true, Position = 30)]
    public partial bool IsConnected { get; internal set; }

    [State(IsDiscrete = true, Position = 31)]
    public partial ServiceStatus Status { get; internal set; }

    [State(Position = 32)]
    public partial string? StatusMessage { get; internal set; }

    // When the status was requested.
    [State(Position = 33)]
    public partial DateTimeOffset? LastUpdated { get; internal set; }

    // Charging session (child subject)

    [State]
    public partial WallboxChargingSession Session { get; internal set; }

    // IPowerSensor (TotalConsumedEnergy implements it directly)

    [Derived]
    [Category("Energy")]
    public decimal? Power => ChargingPower;

    // Derived

    [Derived]
    public string? Title => !string.IsNullOrEmpty(Name) ? Name : SerialNumber;

    [Derived]
    public string IconName => "EvStation";

    [Derived]
    public string? IconColor =>
        IsCharging == true ? "Success" : IsPluggedIn == true ? "Warning" : null;

    // Operation enable conditions. An operation is registered without the Async of its method name.

    [Derived]
    [PropertyAttribute("Lock", KnownAttributes.IsEnabled)]
    public bool Lock_IsEnabled => IsConnected && IsLocked != true;

    [Derived]
    [PropertyAttribute("Unlock", KnownAttributes.IsEnabled)]
    public bool Unlock_IsEnabled => IsConnected && IsLocked == true;

    [Derived]
    [PropertyAttribute("PauseCharging", KnownAttributes.IsEnabled)]
    public bool PauseCharging_IsEnabled => IsConnected && IsCharging == true;

    [Derived]
    [PropertyAttribute("ResumeCharging", KnownAttributes.IsEnabled)]
    public bool ResumeCharging_IsEnabled => IsConnected && ChargerStatus == WallboxChargerStatus.Paused;

    // The highest current of a charger that does not report its maximum.
    private const int FallbackHighestChargingCurrent = 32;

    // Constructor

    public WallboxCharger(IHttpClientFactory httpClientFactory, ILogger<WallboxCharger> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _stateWrites = new StateWriteQueue(logger);

        Name = string.Empty;
        Email = string.Empty;
        Password = string.Empty;
        SerialNumber = string.Empty;
        PollingInterval = TimeSpan.FromSeconds(90);
        RetryInterval = TimeSpan.FromSeconds(60);

        IsConnected = false;
        Status = ServiceStatus.Stopped;
        StatusMessage = null;
        LastUpdated = null;
        ChargerStatus = WallboxChargerStatus.Unknown;
        IsPluggedIn = null;
        IsCharging = null;
        ChargingPower = null;
        ChargingCurrent = null;
        MaximumAvailableChargingCurrent = null;
        ChargingCurrentLimit = null;
        MaximumChargingPower = null;
        IsLocked = null;
        TotalConsumedEnergy = null;
        EnergyPrice = null;
        Currency = null;
        IsEcoSmartEnabled = null;
        EcoSmartMode = null;
        Model = null;
        ProductCode = null;
        HardwareRevision = null;
        SoftwareVersion = null;
        AvailableSoftwareUpdate = null;
        Session = new WallboxChargingSession();
    }

    internal void SetClient(WallboxClient? client) => _client = client;

    // Runs a request on the thread pool after the running one, so that neither it nor a request that waits for it needs the context of its
    // caller.
    private Task RunRequestAsync(Func<Task> request, CancellationToken cancellationToken)
    {
        // Here and not on the thread pool, so that the requests run in the order of the calls. Only this wait is canceled and not the start on
        // the thread pool, which has to release the lock.
        var entering = _requestLock.WaitAsync(cancellationToken);
        return Task.Run(async () =>
        {
            await entering;
            try
            {
                await request();
            }
            finally
            {
                _requestLock.Release();
            }
        }, CancellationToken.None);
    }

    // Sends a command after the running request, for the charger that was configured when it was called, and reads the status once, without
    // waiting until it is applied. Throws InvalidOperationException when the charger has not answered since its serial number was set, when
    // another charger was configured while the command waited, when there is no client, or when the cloud did not confirm the command. Once the
    // cloud accepted the command, a failing status read is logged and does not fail the command, unless the caller canceled.
    //
    // Everything that awaits this uses ConfigureAwait(false): the caller can block its context until the command completes.
    private async Task SendCommandAsync(Func<WallboxClient, string, Task> send, CancellationToken cancellationToken)
    {
        // The caller can have decided the command for the former charger a moment ago, and cannot know that the number has changed since then.
        var charger = _configuredCharger;
        ThrowIfNotAnswered(charger);

        await RunRequestAsync(async () =>
        {
            if (charger.SerialNumber != _configuredCharger.SerialNumber)
            {
                throw new InvalidOperationException($"The command was not sent, because it was for the charger {charger.SerialNumber} and another one is configured now.");
            }

            ThrowIfNotAnswered(charger);

            // Not refused while IsConnected is false: it stays false until the next successful poll, also when the cloud is reachable again.
            var client = _client ?? throw new InvalidOperationException("The charger is not connected.");
            try
            {
                await send(client, charger.SerialNumber);
            }
            catch (Exception exception) when (
                exception is HttpRequestException ||
                (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                throw new InvalidOperationException($"The Wallbox cloud did not confirm the command: {exception.Message}", exception);
            }

            try
            {
                await ReadStatusAsync(client, charger, applied: null, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(exception, "Wallbox {SerialNumber} accepted a command, but reading its status afterwards failed", charger.SerialNumber);
            }
        }, cancellationToken).ConfigureAwait(false);

        // Not awaited: a write can wait for a lock that a change observer holds while it waits for this command.
        _ = Task.Run(_stateWrites.Drain, CancellationToken.None);
    }

    // The charger is also compared with the configured one, because the write that clears the answered charger after a change of the serial
    // number can still be queued.
    private void ThrowIfNotAnswered(ConfiguredCharger charger)
    {
        if (charger != _configuredCharger || _answeredCharger != charger)
        {
            throw new InvalidOperationException($"The command was not sent, because the charger {charger.SerialNumber} has not answered yet.");
        }
    }

    // IVehicleChargerController: title, icon and units of the operations come from the interfaces.

    public Task PauseChargingAsync(CancellationToken cancellationToken) =>
        SendCommandAsync((client, serialNumber) => client.PauseAsync(serialNumber, cancellationToken), cancellationToken);

    public Task ResumeChargingAsync(CancellationToken cancellationToken) =>
        SendCommandAsync((client, serialNumber) => client.ResumeAsync(serialNumber, cancellationToken), cancellationToken);

    // Device-specific operations

    [Operation(Title = "Lock", Icon = "Lock")]
    [Category("Lock")]
    public Task LockAsync(CancellationToken cancellationToken) =>
        SendCommandAsync((client, serialNumber) => client.LockAsync(serialNumber, cancellationToken), cancellationToken);

    [Operation(Title = "Unlock", Icon = "LockOpen", RequiresConfirmation = true)]
    [Category("Lock")]
    public Task UnlockAsync(CancellationToken cancellationToken) =>
        SendCommandAsync((client, serialNumber) => client.UnlockAsync(serialNumber, cancellationToken), cancellationToken);

    public async Task SetChargingCurrentLimitAsync(decimal amperes, CancellationToken cancellationToken)
    {
        var highestCurrent = MaximumAvailableChargingCurrent ?? FallbackHighestChargingCurrent;
        if (amperes < MinimumAvailableChargingCurrent || amperes > highestCurrent)
        {
            throw new ArgumentOutOfRangeException(nameof(amperes), amperes,
                $"The current must be from {MinimumAvailableChargingCurrent} A to {highestCurrent} A.");
        }

        if (amperes != decimal.Truncate(amperes))
        {
            throw new ArgumentOutOfRangeException(nameof(amperes), amperes, "The charger takes only whole amperes.");
        }

        await SendCommandAsync((client, serialNumber) => client.SetMaximumChargingCurrentAsync(serialNumber, (int)amperes, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
    }

    [Operation(Title = "Set Energy Price")]
    [Category("Energy")]
    public Task SetEnergyPriceAsync(decimal pricePerKwh, CancellationToken cancellationToken) =>
        SendCommandAsync((client, serialNumber) => client.SetEnergyPriceAsync(serialNumber, pricePerKwh, cancellationToken), cancellationToken);

    [Operation(Title = "Set ICP Max Current", RequiresConfirmation = true)]
    [Category("Charging")]
    public Task SetIcpMaxCurrentAsync(int amperes, CancellationToken cancellationToken) =>
        SendCommandAsync((client, serialNumber) => client.SetIcpMaxCurrentAsync(serialNumber, amperes, cancellationToken), cancellationToken);

    [Operation(Title = "Set Eco-Smart Mode")]
    [Category("Energy")]
    public Task SetEcoSmartAsync(WallboxEcoSmartMode mode, CancellationToken cancellationToken) =>
        SendCommandAsync((client, serialNumber) => client.SetEcoSmartAsync(serialNumber, mode, cancellationToken), cancellationToken);

    [Operation(Title = "Reboot", RequiresConfirmation = true)]
    [Category("Device")]
    public Task RebootAsync(CancellationToken cancellationToken) =>
        SendCommandAsync((client, serialNumber) => client.RebootAsync(serialNumber, cancellationToken), cancellationToken);

    [Operation(Title = "Update Firmware", RequiresConfirmation = true)]
    [Category("Device")]
    public Task UpdateFirmwareAsync(CancellationToken cancellationToken) =>
        SendCommandAsync((client, serialNumber) => client.UpdateFirmwareAsync(serialNumber, cancellationToken), cancellationToken);

    // Charge port lock operations (v1 parity)
    // Wallbox has no dedicated charge port lock API. The Type 2 connector locks
    // mechanically while a charging session is active and unlocks when paused.
    // These operations therefore toggle pause/resume to control the physical latch.

    [Operation(Title = "Toggle Charge Port Lock", RequiresConfirmation = true)]
    [Category("Lock")]
    public async Task ToggleChargePortLockAsync(CancellationToken cancellationToken)
    {
        if (ChargerStatus == WallboxChargerStatus.Paused)
            await ResumeChargingAsync(cancellationToken).ConfigureAwait(false);
        else
            await UnlockChargePortAsync(cancellationToken).ConfigureAwait(false);
    }

    [Operation(Title = "Lock Charge Port")]
    [Category("Lock")]
    public async Task LockChargePortAsync(CancellationToken cancellationToken)
    {
        // Resume charging to re-engage the connector latch
        if (ChargerStatus == WallboxChargerStatus.Paused)
            await ResumeChargingAsync(cancellationToken).ConfigureAwait(false);
    }

    [Operation(Title = "Unlock Charge Port", RequiresConfirmation = true)]
    [Category("Lock")]
    public async Task UnlockChargePortAsync(CancellationToken cancellationToken)
    {
        // The Type 2 connector latch disengages when the session is paused.
        // If actively charging, we pause to release the latch. If idle but plugged in
        // (e.g., WaitingForCarDemand), we resume first to start a session, which can
        // then be paused to release the latch. Tested with Tesla Model 3 (v1, 2024-08).
        if (ChargerStatus != WallboxChargerStatus.Paused)
        {
            if (IsCharging == true)
                await PauseChargingAsync(cancellationToken).ConfigureAwait(false);
            else
                await ResumeChargingAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    // BackgroundService

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            if (string.IsNullOrEmpty(SerialNumber) || string.IsNullOrEmpty(Email) || string.IsNullOrEmpty(Password))
            {
                PostServiceStatus(ServiceStatus.Stopped, "Missing configuration (email, password, or serial number)");
                try
                {
                    await _configChangedSignal.WaitAsync(stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                continue;
            }

            try
            {
                PostServiceStatus(ServiceStatus.Starting, "Connecting...");

                _client = new WallboxClient(_httpClientFactory, Email, Password);
                await PollAsync(stoppingToken);

                _stateWrites.Post(() => Status = ServiceStatus.Running);

                await RunPollingLoopAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                // The poll or the polling loop has queued the failure.
                _logger.LogError(exception, "Wallbox {SerialNumber} connection failed", SerialNumber);

                await Task.Delay(RetryInterval, stoppingToken);
            }
        }

        PostServiceStatus(ServiceStatus.Stopped, null);
    }

    private void PostServiceStatus(ServiceStatus status, string? message) => _stateWrites.Post(() =>
    {
        Status = status;
        StatusMessage = message;
    });

    // A state write.
    private void WriteFailure(string message)
    {
        IsConnected = false;
        Status = ServiceStatus.Error;
        StatusMessage = message;
    }

    private async Task RunPollingLoopAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PollAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                // The poll has queued its failure itself.
                _logger.LogWarning(exception, "Wallbox {SerialNumber} poll failed", SerialNumber);
                return;
            }

            try
            {
                var signaled = await _configChangedSignal.WaitAsync(PollingInterval, stoppingToken);
                if (signaled)
                {
                    _client = null;
                    _sessionsSerialNumber = null;
                    _stateWrites.Post(() =>
                    {
                        _sessionEnergy = null;
                        TotalConsumedEnergy = null;
                    });
                    return;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _stateWrites.Post(() => WriteFailure(exception.Message));
                throw;
            }
        }
    }

    // Null means that there is no status, as before the first one: every value is then unknown and the charger is not connected.
    internal void ApplyStatus(ChargerStatusResponse? status)
    {
        var chargerStatus = status?.Status ?? WallboxChargerStatus.Unknown;

        // Disconnected means the charger itself has no connection to the cloud (power or network loss);
        // a charger without a car reports Ready. The other values are then the last ones it sent.
        var isConnected = status is not null && chargerStatus is not WallboxChargerStatus.Disconnected;

        // The states derived from the inputs below are unknown or false while the charger is not connected, so it is disconnected before
        // and connected after their inputs are written: no observer sees a mix of the former and the new status.
        if (!isConnected)
        {
            IsConnected = false;
        }

        StatusMessage = chargerStatus is WallboxChargerStatus.Disconnected ? "Charger is offline" : null;

        WriteControlInputs(
            chargerStatus,
            isLocked: status?.ConfigData?.Locked switch
            {
                1 => true,
                0 => false,
                _ => null
            },
            isEcoSmartEnabled: status?.ConfigData?.Ecosmart?.IsEnabled);

        // Ready overrides the Finished flag; all other statuses (including future ones) fall back to it.
        var isPluggedIn = isConnected ? chargerStatus is not WallboxChargerStatus.Ready && status?.IsFinished != true : (bool?)null;
        var isCharging = isConnected ? chargerStatus is WallboxChargerStatus.Charging or WallboxChargerStatus.Discharging : (bool?)null;

        // IconColor shows charging over plugged in, so charging is written first when it starts and last when it stops.
        if (isCharging == true)
        {
            IsCharging = isCharging;
            IsPluggedIn = isPluggedIn;
        }
        else
        {
            IsPluggedIn = isPluggedIn;
            IsCharging = isCharging;
        }

        ChargingPower = status?.ChargingPowerInKw * 1000m;

        // Workaround: Pulsar MAX firmware always returns charging_speed=0.
        ChargingCurrent = status is null
            ? null
            : status.ChargingCurrent > 0
                ? status.ChargingCurrent
                : status is { CurrentMode: { } phases and > 0, ChargingPowerInKw: { } powerInKw and > 0 }
                    ? Math.Round(powerInKw * 1000m / (230m * phases), 1)
                    : 0;

        // max_available_power from the API is actually the hardware max current in amps
        MaximumAvailableChargingCurrent = status?.MaxAvailablePower > 0
            ? status.MaxAvailablePower
            : null;

        ChargingCurrentLimit = status?.ConfigData?.MaximumChargingCurrent;

        MaximumChargingPower = status is { MaxAvailablePower: { } maximumCurrent and > 0, CurrentMode: { } currentPhases and > 0 }
            ? maximumCurrent * 230m * currentPhases
            : null;

        // Current session
        Session.IsCharging = isCharging == true;
        Session.ChargeLevel = status?.StateOfCharge / 100m;
        Session.AddedEnergy = status?.AddedEnergy * 1000m;
        Session.AddedGreenEnergy = status?.AddedGreenEnergy * 1000m;
        Session.AddedGridEnergy = status?.AddedGridEnergy * 1000m;
        Session.AddedRange = status?.AddedRange;
        Session.ChargingTime = status?.ChargingTime is { } chargingSeconds ? TimeSpan.FromSeconds(chargingSeconds) : null;
        Session.SessionCost = status is { AddedEnergy: > 0, Cost: 0 } ? null : status?.Cost;

        // Energy pricing
        EnergyPrice = status?.ConfigData?.EnergyPrice;
        Currency = status?.ConfigData?.Currency?.Symbol;

        // Eco-Smart
        EcoSmartMode = status?.ConfigData?.Ecosmart is { } eco
            ? eco.IsEnabled ? (WallboxEcoSmartMode)eco.Mode : WallboxEcoSmartMode.Disabled
            : null;

        // Device info
        ProductCode = status?.ConfigData?.PartNumber;
        Model = MapPartNumberToModel(status?.ConfigData?.PartNumber);
        HardwareRevision = null; // Not available from API

        // Software
        SoftwareVersion = status?.ConfigData?.Software?.CurrentVersion;
        AvailableSoftwareUpdate = status?.ConfigData?.Software?.IsUpdateAvailable == true
            ? status.ConfigData.Software.LatestVersion
            : null;

        if (isConnected)
        {
            IsConnected = true;
        }
    }

    // ControlStatus takes the first that applies of: a status of rank 1, IsLocked (rank 2), a status of rank 3, IsEcoSmartEnabled (rank 4) and a
    // status of rank 5. The inputs that start to apply are written from the first rank on, then the ones that stop from the last rank on, so
    // that every write shows the control status of the former or of the new status.
    private void WriteControlInputs(WallboxChargerStatus status, bool? isLocked, bool? isEcoSmartEnabled)
    {
        var formerRank = GetControlRank(ChargerStatus);
        var newRank = GetControlRank(status);
        var statusStep = newRank <= formerRank ? newRank : 10 - formerRank;
        var lockStep = isLocked == true ? 2 : 8;
        var ecoSmartStep = isEcoSmartEnabled == true ? 4 : 6;
        for (var step = 1; step <= 9; step++)
        {
            if (step == statusStep)
            {
                ChargerStatus = status;
            }

            if (step == lockStep)
            {
                IsLocked = isLocked;
            }

            if (step == ecoSmartStep)
            {
                IsEcoSmartEnabled = isEcoSmartEnabled;
            }
        }
    }

    // The rank of a status in the order of ControlStatus, 6 when it does not decide it.
    private static int GetControlRank(WallboxChargerStatus status) => status switch
    {
        WallboxChargerStatus.Unknown or WallboxChargerStatus.Disconnected or WallboxChargerStatus.Error or WallboxChargerStatus.WaitingMidFailed
            or WallboxChargerStatus.WaitingMidSafetyMarginExceeded or WallboxChargerStatus.Updating or WallboxChargerStatus.Locked
            or WallboxChargerStatus.LockedCarConnected => 1,
        WallboxChargerStatus.Scheduled or WallboxChargerStatus.WaitingInQueueByEcoSmart => 3,
        WallboxChargerStatus.WaitingInQueueByPowerSharing or WallboxChargerStatus.WaitingInQueueByPowerBoost => 5,
        _ => 6
    };

    // Returns once the status is applied, or dropped because the serial number changed, and throws when reading or applying it failed, after it
    // has queued the failure.
    internal async Task PollAsync(CancellationToken cancellationToken)
    {
        if (_client is not { } client)
        {
            return;
        }

        var serialNumber = string.Empty;
        var applied = new TaskCompletionSource<ChargerStatusResponse?>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await RunRequestAsync(async () =>
            {
                var charger = _configuredCharger;
                serialNumber = charger.SerialNumber;
                try
                {
                    await ReadStatusAsync(client, charger, applied, cancellationToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    // Under the lock, so that the status of a command that runs after this poll is applied after the failure.
                    _stateWrites.Enqueue(() => WriteFailure(exception.Message));
                    throw;
                }
            }, cancellationToken);
        }
        finally
        {
            _stateWrites.Drain();
        }

        // Another thread can be applying the writes, and the caller expects to see the status.
        ChargerStatusResponse? status;
        try
        {
            status = await applied.Task.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Nobody waits for the queued write anymore, so its failure would otherwise be an unobserved task exception.
            _ = applied.Task.ContinueWith(
                task => _logger.LogWarning(task.Exception?.InnerException, "Applying the status of Wallbox {SerialNumber} failed", serialNumber),
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            throw;
        }

        // Not while the request lock is held, because it can take long and a command must not wait for it.
        if (status?.ConfigData is { GroupId: > 0, ChargerId: > 0 } configuration)
        {
            await ReadSessionsAsync(client, serialNumber, configuration, cancellationToken);
        }
    }

    // The caller holds the request lock, so that the statuses are queued in the order of their requests. Completes applied with the status once
    // it is applied, with null when it is dropped and with the exception when applying it failed.
    private async Task ReadStatusAsync(
        WallboxClient client, ConfiguredCharger charger, TaskCompletionSource<ChargerStatusResponse?>? applied, CancellationToken cancellationToken)
    {
        var requestedAt = DateTimeOffset.UtcNow;
        var status = await client.GetChargerStatusAsync(charger.SerialNumber, cancellationToken);
        _stateWrites.Enqueue(() => WriteStatus(charger, requestedAt, status, applied));
    }

    // A state write.
    private void WriteStatus(
        ConfiguredCharger charger, DateTimeOffset requestedAt, ChargerStatusResponse status, TaskCompletionSource<ChargerStatusResponse?>? applied)
    {
        if (charger.Generation != _configuredCharger.Generation)
        {
            applied?.SetResult(null);
            return;
        }

        try
        {
            _answeredCharger = charger;
            ApplyStatus(status);
            ApplyTotalConsumedEnergy();

            // Last, and cleared first in ClearValues, so that nobody takes old values for those of the new time.
            LastUpdated = requestedAt;
        }
        catch (Exception exception)
        {
            try
            {
                // Values partly from this status and partly from the former one must not be shown as a status of this charger.
                ClearValues();
                if (applied is not null)
                {
                    WriteFailure(exception.Message);
                }
            }
            finally
            {
                if (applied is null)
                {
                    _logger.LogWarning(exception, "Applying the status of Wallbox {SerialNumber} failed", charger.SerialNumber);
                }
                else
                {
                    applied.SetException(exception);
                }
            }

            return;
        }

        applied?.SetResult(status);
    }

    // Session energy aggregation per year. Completed years are fetched once
    // and cached for the service lifetime. Only the current year is re-fetched
    // every 30 min. Session energy values are in Wh.
    private async Task ReadSessionsAsync(
        WallboxClient client, string serialNumber, ChargerConfiguration configuration, CancellationToken cancellationToken)
    {
        if (_sessionsSerialNumber != serialNumber)
        {
            _sessionsSerialNumber = serialNumber;
            _lastSessionsRetrieval = DateTimeOffset.MinValue;
            _yearlySessionEnergy.Clear();
        }

        if (DateTimeOffset.UtcNow <= _lastSessionsRetrieval.AddMinutes(30))
        {
            return;
        }

        try
        {
            var currentYear = DateTimeOffset.UtcNow.Year;

            // Cache completed years (fetched once per service lifetime)
            for (var year = currentYear - 1; year >= 2019; year--)
            {
                if (_yearlySessionEnergy.ContainsKey(year))
                    continue;

                var yearStart = new DateTimeOffset(year, 1, 1, 0, 0, 0, TimeSpan.Zero);
                var yearEnd = new DateTimeOffset(year + 1, 1, 1, 0, 0, 0, TimeSpan.Zero);
                var sessions = await client.GetChargingSessionsAsync(
                    configuration.GroupId, configuration.ChargerId, yearStart, yearEnd, cancellationToken);
                _yearlySessionEnergy[year] = sessions.Sum(s => s.Attributes?.Energy ?? 0);
            }

            // Always re-fetch current year
            {
                var yearStart = new DateTimeOffset(currentYear, 1, 1, 0, 0, 0, TimeSpan.Zero);
                var sessions = await client.GetChargingSessionsAsync(
                    configuration.GroupId, configuration.ChargerId, yearStart, DateTimeOffset.UtcNow, cancellationToken);
                _yearlySessionEnergy[currentYear] = sessions.Sum(s => s.Attributes?.Energy ?? 0);
            }

            // A request can return without observing the cancellation.
            cancellationToken.ThrowIfCancellationRequested();

            _lastSessionsRetrieval = DateTimeOffset.UtcNow;
            var energy = _yearlySessionEnergy.Values.Sum();
            _stateWrites.Post(() =>
            {
                _sessionEnergy = new SessionEnergy(serialNumber, energy);
                ApplyTotalConsumedEnergy();
            });
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(exception, "Failed to retrieve charging sessions");
        }
    }

    // A state write, so the current session comes from the last applied status. Adds the energy of the current session, which is not yet in
    // the sessions. The sessions can have been read for a former charger, whose energy must not be shown.
    private void ApplyTotalConsumedEnergy()
    {
        var sessions = _sessionEnergy;
        TotalConsumedEnergy = GetTotalConsumedEnergy(
            TotalConsumedEnergy,
            sessions?.SerialNumber == _answeredCharger?.SerialNumber ? sessions?.Energy : null,
            IsPluggedIn == true ? Session.AddedEnergy ?? 0 : 0);
    }

    // Setting the same number changes nothing, also in a context without an equality check.
    partial void OnSerialNumberChanging(ref string newValue, ref bool cancel) => cancel = newValue == SerialNumber;

    partial void OnSerialNumberChanged(string newValue)
    {
        // Under the lock that the writes of the number take, so that concurrent changes count up in turn and the last one holds the number
        // that was written last.
        ConfiguredCharger charger;
        lock (((IInterceptorSubject)this).SyncRoot)
        {
            charger = new ConfiguredCharger(_configuredCharger.Generation + 1, SerialNumber);
            _configuredCharger = charger;
        }

        _stateWrites.Post(() => WriteSerialNumberChange(charger.Generation));
    }

    // A state write.
    private void WriteSerialNumberChange(long generation)
    {
        // Without a status there is nothing to clear, also while the constructor sets the first number before Session exists. A status that
        // was requested for the new number can have been applied before the change queued this.
        if (_answeredCharger is not { } charger || charger.Generation >= generation)
        {
            return;
        }

        ClearValues();
    }

    // A state write.
    private void ClearValues()
    {
        _answeredCharger = null;
        LastUpdated = null;
        ApplyStatus(null);
        TotalConsumedEnergy = null;
    }

    // A serial number and the count of its changes, so that a former charger differs from the same one configured again.
    private sealed record ConfiguredCharger(long Generation, string SerialNumber);

    private sealed record SessionEnergy(string SerialNumber, decimal Energy);

    /// <summary>
    /// Gets the lifetime energy from the finished sessions and the current one, or <c>null</c> before the sessions were read.
    /// </summary>
    internal static decimal? GetTotalConsumedEnergy(decimal? currentValue, decimal? sessionsEnergy, decimal currentSessionEnergy)
    {
        if (sessionsEnergy == null)
            return null;

        // After unplugging, the finished session appears in the sessions only at the next refresh (up to 30 min).
        var value = sessionsEnergy.Value + currentSessionEnergy;
        return currentValue > value ? currentValue : value;
    }

    private static string? MapPartNumberToModel(string? partNumber)
    {
        if (string.IsNullOrEmpty(partNumber))
            return null;

        if (partNumber.Length < 3)
            return partNumber;

        return partNumber[..3] switch
        {
            "PLP" => "Pulsar MAX",
            "PLM" => "Pulsar MAX",
            "PLS" => "Pulsar Plus",
            "CPB" => "Commander 2",
            "CPC" => "Commander 2",
            "QSA" => "Quasar",
            "QSB" => "Quasar 2",
            "SPB" => "Supernova",
            "CMX" => "Copper SB",
            _ => partNumber
        };
    }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken = default)
    {
        try { _configChangedSignal.Release(); }
        catch (SemaphoreFullException) { }
        return Task.CompletedTask;
    }

    public override void Dispose()
    {
        _configChangedSignal.Dispose();
        base.Dispose();
    }
}
