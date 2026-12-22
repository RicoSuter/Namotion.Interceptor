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
    IIconProvider
{
    // A change observer runs on the thread that writes the property, and may call and wait for any operation, also while it holds the lock of
    // the subject or blocks its synchronization context. So:
    // - The requests to the cloud run one after the other under _requestLock, on the thread pool, and the holder of the lock reads and writes no
    //   property, because that takes the lock of the subject, which the caller can hold.
    // - Every write of the state goes through _stateWrites, outside of any lock. A request queues its result before it releases the lock, so
    //   the results are applied in the order of the requests. Methods that call _stateWrites.ThrowIfNotDraining and fields marked as state
    //   writes run or are touched only there. A state write may read properties, because it takes the lock of the subject anyway.
    // - LastUpdated is written last and cleared first, so that nobody takes old values for those of the new time.
    // - The states that combine several values, such as ControlStatus, are stored and not derived: a derived one changes with each of its
    //   inputs and can show a value of neither the former nor the new status. Every write of an input writes them again (WriteCombinedStates).
    // - Every await on the path of a caller uses ConfigureAwait(false), because the caller can block its context until the operation completes.
    // - A command does not wait for its status to be applied, because a write can wait for a lock that the observer that waits for the command
    //   holds. The drain that the command starts on the thread pool may still write after the service stopped.
    // - The first request takes the serial number, and the instance serves only that number: it cannot show another charger without values of
    //   the former one, so a new number creates it again (RecreateOnChange). While the stored number differs, as until the new instance
    //   replaces this one, it is paused: it refuses every operation, starts no request, drops the results that arrive and shows no values,
    //   which WritePause clears once when it pauses. When the stored number is that number again, as after a failed save of a new one, it
    //   resumes: the change wakes the service, and the next status shows the values again. Each check compares the stored number under
    //   _serialNumberLock (TryGetRequestSerialNumber), right before each request, so that nothing reaches another charger also when the write
    //   of the number has not reached OnSerialNumberChanged yet, or never does because it failed after the store.

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<WallboxCharger> _logger;
    private readonly SemaphoreSlim _configChangedSignal = new(0, 1);
    private readonly SemaphoreSlim _requestLock = new(1, 1);
    private readonly StateWriteQueue _stateWrites;

    // Guards _requestedSerialNumber and _isPaused. Only fields and the queue of the state writes are touched while it is held.
    private readonly Lock _serialNumberLock = new();

    // The number that the requests go to, null before the first request.
    private string? _requestedSerialNumber;

    // Whether the last check found another number stored, so that a pause clears the values once and a resume wakes the service once. Whether
    // the charger is paused depends on the stored number alone.
    private bool _isPaused;

    private volatile WallboxClient? _client;

    // Used by the polling loop only.
    private WallboxSessionEnergyReader _sessionEnergyReader = new(TimeProvider.System);

    // State writes only.
    private decimal? _sessionEnergy;

    // Whether the shown values come from a status, which a command requires. Written by the state writes, and cleared by a pause.
    private volatile bool _hasAnswered;

    // Configuration

    [Configuration]
    public partial string Name { get; set; }

    [Configuration]
    public partial string Email { get; set; }

    [Configuration(IsSecret = true)]
    public partial string Password { get; set; }

    /// <summary>
    /// Gets or sets the serial number of the charger. The first request to the cloud takes the number, and the instance serves only that one:
    /// while another number is set, it is paused. It then shows no values, refuses every operation with an
    /// <see cref="InvalidOperationException"/> and starts no request, until that number is set again.
    /// </summary>
    [Configuration(RecreateOnChange = true)]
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
    public decimal? MinimumChargingCurrentLimit => IVehicleChargerCurrentLimitState.LowestChargingCurrentLimit;

    // max_available_power from the API is actually the hardware max current in amps
    [State(Unit = StateUnit.Ampere, Position = 7)]
    [Category("Charging")]
    public partial decimal? MaximumChargingCurrentLimit { get; internal set; }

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

    [State("Paused", IsDiscrete = true, Position = 18)]
    [Category("Charging")]
    public partial bool? IsPaused { get; internal set; }

    [State(IsDiscrete = true, Position = 19)]
    [Category("Charging")]
    public partial VehicleChargerControlStatus? ControlStatus { get; internal set; }

    [State(IsDiscrete = true, Position = 20)]
    [Category("Charging")]
    public partial bool? IsWaitingForPower { get; internal set; }

    // IDeviceInfo

    [Derived]
    [State(Position = 21)]
    public string Manufacturer => "Wallbox";

    [State(Position = 22)]
    public partial string? Model { get; internal set; }

    [State(Position = 23)]
    public partial string? ProductCode { get; internal set; }

    [State(Position = 24)]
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

    public partial string? IconColor { get; internal set; }

    // Operation enable conditions. An operation is registered without the Async of its method name.

    [PropertyAttribute("Lock", KnownAttributes.IsEnabled)]
    public partial bool Lock_IsEnabled { get; internal set; }

    [PropertyAttribute("Unlock", KnownAttributes.IsEnabled)]
    public partial bool Unlock_IsEnabled { get; internal set; }

    [PropertyAttribute("PauseCharging", KnownAttributes.IsEnabled)]
    public partial bool PauseCharging_IsEnabled { get; internal set; }

    [PropertyAttribute("ResumeCharging", KnownAttributes.IsEnabled)]
    public partial bool ResumeCharging_IsEnabled { get; internal set; }

    // The highest limit that a charger accepts while it does not report its maximum.
    private const int FallbackMaximumChargingCurrentLimit = 32;

    internal const string PausedMessage =
        "The serial number of this charger changed: it is created again with the new number, or works again once the former number is configured again.";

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
        MaximumChargingCurrentLimit = null;
        ChargingCurrentLimit = null;
        MaximumChargingPower = null;
        IsLocked = null;
        IsPaused = null;
        ControlStatus = null;
        IsWaitingForPower = null;
        IconColor = null;
        Lock_IsEnabled = false;
        Unlock_IsEnabled = false;
        PauseCharging_IsEnabled = false;
        ResumeCharging_IsEnabled = false;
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

    // For tests only, before the first poll.
    internal void SetSessionsTimeProvider(TimeProvider timeProvider) => _sessionEnergyReader = new WallboxSessionEnergyReader(timeProvider);

    internal bool IsRequestRunning => _requestLock.CurrentCount == 0;

    private Task RunRequestAsync(Func<Task> request, CancellationToken cancellationToken)
    {
        // Here and not on the thread pool, so that the requests run in the order of the calls: SemaphoreSlim serves the waiters of WaitAsync first
        // in, first out. Only this wait is canceled and not the start on the thread pool, which has to release the lock.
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

    // Reads the status after the command, without waiting until it is applied. Awaited with ConfigureAwait(false) (see the class comment).
    private async Task SendCommandAsync(Func<WallboxClient, string, Task> send, CancellationToken cancellationToken)
    {
        try
        {
            GetCommandSerialNumber(isRequest: false);
            await RunRequestAsync(async () =>
            {
                var serialNumber = GetCommandSerialNumber(isRequest: true);

                // Not refused while IsConnected is false: it stays false until the next successful poll, also when the cloud is reachable again.
                var client = _client ?? throw new InvalidOperationException("The charger is not connected.");
                try
                {
                    await send(client, serialNumber);
                }
                catch (Exception exception) when (
                    exception is HttpRequestException ||
                    (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
                {
                    throw new InvalidOperationException($"The Wallbox cloud did not confirm the command: {exception.Message}", exception);
                }

                // The command reached the charger, but a paused one starts no further request.
                if (!TryGetRequestSerialNumber(isRequest: true, out _))
                {
                    return;
                }

                try
                {
                    await ReadStatusAsync(client, serialNumber, applied: null, cancellationToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    _logger.LogWarning(exception, "Wallbox {SerialNumber} accepted a command, but reading its status afterwards failed", serialNumber);
                }
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // Also after a refusal, which can have queued the clearing of a pause.
            _ = Task.Run(_stateWrites.Drain, CancellationToken.None);
        }
    }

    // On the thread of the caller and again under the request lock, where isRequest takes the serial number for the requests at the first one.
    private string GetCommandSerialNumber(bool isRequest)
    {
        if (!TryGetRequestSerialNumber(isRequest, out var serialNumber))
        {
            throw new InvalidOperationException(PausedMessage);
        }

        if (!_hasAnswered)
        {
            throw new InvalidOperationException($"The command was not sent, because the charger {serialNumber} has not answered yet.");
        }

        return serialNumber;
    }

    // Returns false while the charger is paused, that is while the stored number is not the one that the requests go to. With isRequest, the
    // first call takes the stored number for the requests. The caller drains, because a pause queues the clearing of the values.
    private bool TryGetRequestSerialNumber(bool isRequest, out string serialNumber)
    {
        bool isPaused;
        bool isResumed;
        lock (_serialNumberLock)
        {
            // The field and not the property, whose read can take the lock of the subject, which the caller can hold.
            serialNumber = Volatile.Read(ref _SerialNumber);
            if (_requestedSerialNumber is null)
            {
                _requestedSerialNumber = isRequest ? serialNumber : null;
                return true;
            }

            isPaused = _requestedSerialNumber != serialNumber;
            isResumed = _isPaused && !isPaused;
            if (isPaused && !_isPaused)
            {
                // Under the lock, so that the clearing is queued before the writes of a status that a later resume requests, and a command is
                // refused from here on until a status has answered again.
                _hasAnswered = false;
                _stateWrites.Enqueue(WritePause);
            }

            _isPaused = isPaused;
        }

        if (isResumed)
        {
            // The service polls at once and not only after its interval.
            SignalConfigurationChange();
        }

        return !isPaused;
    }

    // A check of TryGetRequestSerialNumber that does not take the number. The caller drains.
    private bool IsServing() => TryGetRequestSerialNumber(isRequest: false, out _);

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
        var maximumLimit = MaximumChargingCurrentLimit ?? FallbackMaximumChargingCurrentLimit;
        if (amperes < MinimumChargingCurrentLimit || amperes > maximumLimit)
        {
            throw new ArgumentOutOfRangeException(nameof(amperes), amperes,
                $"The current must be from {MinimumChargingCurrentLimit} A to {maximumLimit} A.");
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
        ThrowIfPaused();
        if (ChargerStatus == WallboxChargerStatus.Paused)
            await ResumeChargingAsync(cancellationToken).ConfigureAwait(false);
        else
            await UnlockChargePortAsync(cancellationToken).ConfigureAwait(false);
    }

    [Operation(Title = "Lock Charge Port")]
    [Category("Lock")]
    public async Task LockChargePortAsync(CancellationToken cancellationToken)
    {
        ThrowIfPaused();

        // Resume charging to re-engage the connector latch
        if (ChargerStatus == WallboxChargerStatus.Paused)
            await ResumeChargingAsync(cancellationToken).ConfigureAwait(false);
    }

    [Operation(Title = "Unlock Charge Port", RequiresConfirmation = true)]
    [Category("Lock")]
    public async Task UnlockChargePortAsync(CancellationToken cancellationToken)
    {
        ThrowIfPaused();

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

    // For the charge port operations, which can return without sending a command, the check that would refuse a paused charger.
    private void ThrowIfPaused()
    {
        if (!IsServing())
        {
            // On the thread pool as after a command, because this call can have queued the clearing of a pause.
            _ = Task.Run(_stateWrites.Drain, CancellationToken.None);
            throw new InvalidOperationException(PausedMessage);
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

                _stateWrites.Post(() =>
                {
                    if (IsServing())
                    {
                        Status = ServiceStatus.Running;
                    }
                });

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

    // A paused charger keeps the status that says why.
    private void PostServiceStatus(ServiceStatus status, string? message) => _stateWrites.Post(() =>
    {
        if (IsServing())
        {
            Status = status;
            StatusMessage = message;
        }
    });

    private void WriteFailure(string message)
    {
        _stateWrites.ThrowIfNotDraining();
        if (!IsServing())
        {
            return;
        }

        IsConnected = false;
        WriteCombinedStates(WallboxStatusMapper.MapCombinedStates(isConnected: false, ChargerStatus, IsLocked, IsEcoSmartEnabled, IsPluggedIn, IsCharging));
        Status = ServiceStatus.Error;
        StatusMessage = message;
    }

    // Starts with the wait, because the caller has just polled.
    private async Task RunPollingLoopAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var signaled = await _configChangedSignal.WaitAsync(PollingInterval, stoppingToken);
                if (signaled)
                {
                    _client = null;
                    _sessionEnergyReader.Reset();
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
        }
    }

    // For tests only. Applies a status that no request has read, as a state write: on this thread, unless another thread is applying the state
    // writes.
    internal void PostStatus(ChargerStatusResponse? status) => _stateWrites.Post(() => ApplyStatus(status));

    // Null means that there is no status, as before the first one: every value is then unknown and the charger is not connected.
    private void ApplyStatus(ChargerStatusResponse? status)
    {
        _stateWrites.ThrowIfNotDraining();
        var values = WallboxStatusMapper.Map(status);

        // Disconnected before and connected after the values are written, so that an observer that sees the charger connected sees the
        // values of this status.
        if (!values.IsConnected)
        {
            IsConnected = false;
        }

        // A command can read a status while the service waits to retry a failed poll, and the service sets Running only after its next poll.
        if (status is not null && Status == ServiceStatus.Error)
        {
            Status = ServiceStatus.Running;
        }

        StatusMessage = values.StatusMessage;

        ChargerStatus = values.ChargerStatus;
        IsLocked = values.IsLocked;
        IsEcoSmartEnabled = values.IsEcoSmartEnabled;
        IsPluggedIn = values.IsPluggedIn;
        IsCharging = values.IsCharging;

        ChargingPower = values.ChargingPower;
        ChargingCurrent = values.ChargingCurrent;
        MaximumChargingCurrentLimit = values.MaximumChargingCurrentLimit;
        ChargingCurrentLimit = values.ChargingCurrentLimit;
        MaximumChargingPower = values.MaximumChargingPower;

        Session.IsCharging = values.IsCharging == true;
        Session.ChargeLevel = values.SessionChargeLevel;
        Session.AddedEnergy = values.SessionAddedEnergy;
        Session.AddedGreenEnergy = values.SessionAddedGreenEnergy;
        Session.AddedGridEnergy = values.SessionAddedGridEnergy;
        Session.AddedRange = values.SessionAddedRange;
        Session.ChargingTime = values.SessionChargingTime;
        Session.SessionCost = values.SessionCost;

        EnergyPrice = values.EnergyPrice;
        Currency = values.Currency;
        EcoSmartMode = values.EcoSmartMode;

        ProductCode = values.ProductCode;
        Model = values.Model;
        HardwareRevision = null; // Not available from API

        SoftwareVersion = values.SoftwareVersion;
        AvailableSoftwareUpdate = values.AvailableSoftwareUpdate;

        WriteCombinedStates(values.CombinedStates);

        if (values.IsConnected)
        {
            IsConnected = true;
        }
    }

    private void WriteCombinedStates(WallboxCombinedStates states)
    {
        _stateWrites.ThrowIfNotDraining();
        IsPaused = states.IsPaused;
        ControlStatus = states.ControlStatus;
        IsWaitingForPower = states.IsWaitingForPower;
        IconColor = states.IconColor;
        Lock_IsEnabled = states.IsLockEnabled;
        Unlock_IsEnabled = states.IsUnlockEnabled;
        PauseCharging_IsEnabled = states.IsPauseChargingEnabled;
        ResumeCharging_IsEnabled = states.IsResumeChargingEnabled;
    }

    // Returns once the status is applied, or dropped or not requested because the charger is paused, and throws when reading or applying it
    // failed, after it has queued the failure.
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
                if (!TryGetRequestSerialNumber(isRequest: true, out serialNumber))
                {
                    applied.SetResult(null);
                    return;
                }

                try
                {
                    await ReadStatusAsync(client, serialNumber, applied, cancellationToken);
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

        if (status?.ConfigData is not { GroupId: > 0, ChargerId: > 0 } configuration)
        {
            return;
        }

        // Not while the request lock is held, because it can take long and a command must not wait for it. Unknown, as for an offline charger,
        // counts as a running session, so that the former year is not taken as complete too early.
        var hasRunningSession = WallboxStatusMapper.Map(status).IsPluggedIn != false;
        await ReadSessionEnergyAsync(client, configuration, hasRunningSession, cancellationToken);
    }

    // Under the request lock. Completes applied with the status once it is applied, with null when it is dropped and with the exception when
    // applying it failed.
    private async Task ReadStatusAsync(
        WallboxClient client, string serialNumber, TaskCompletionSource<ChargerStatusResponse?>? applied, CancellationToken cancellationToken)
    {
        var requestedAt = DateTimeOffset.UtcNow;
        var status = await client.GetChargerStatusAsync(serialNumber, cancellationToken);
        _stateWrites.Enqueue(() => WriteStatus(serialNumber, requestedAt, status, applied));
    }

    private void WriteStatus(
        string serialNumber, DateTimeOffset requestedAt, ChargerStatusResponse status, TaskCompletionSource<ChargerStatusResponse?>? applied)
    {
        _stateWrites.ThrowIfNotDraining();

        // A status that arrives while the charger is paused belongs to the values that the pause clears.
        if (!IsServing())
        {
            applied?.SetResult(null);
            return;
        }

        try
        {
            _hasAnswered = true;
            ApplyStatus(status);
            ApplyTotalConsumedEnergy();
            LastUpdated = requestedAt;
        }
        catch (Exception exception)
        {
            WriteStatusFailure(serialNumber, exception, applied);
            return;
        }

        applied?.SetResult(status);
    }

    // Each step runs also when the one before throws, because the caller of a poll relies on the failure being written.
    private void WriteStatusFailure(string serialNumber, Exception exception, TaskCompletionSource<ChargerStatusResponse?>? applied)
    {
        _stateWrites.ThrowIfNotDraining();
        try
        {
            // Values partly from this status and partly from the former one must not be shown as a status of this charger.
            ClearValues();
        }
        finally
        {
            try
            {
                WriteFailure(exception.Message);
            }
            finally
            {
                if (applied is null)
                {
                    _logger.LogWarning(exception, "Applying the status of Wallbox {SerialNumber} failed", serialNumber);
                }
                else
                {
                    applied.SetException(exception);
                }
            }
        }
    }

    private async Task ReadSessionEnergyAsync(
        WallboxClient client, ChargerConfiguration configuration, bool hasRunningSession, CancellationToken cancellationToken)
    {
        try
        {
            // Checked before each request, so that a read stops before its next request when the charger pauses.
            if (await _sessionEnergyReader.ReadAsync(client, configuration, hasRunningSession, IsServing, cancellationToken) is { } energy)
            {
                _stateWrites.Enqueue(() =>
                {
                    if (IsServing())
                    {
                        _sessionEnergy = energy;
                        ApplyTotalConsumedEnergy();
                    }
                });
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(exception, "Failed to retrieve charging sessions");
        }
        finally
        {
            _stateWrites.Drain();
        }
    }

    // A state write, so the current session comes from the last applied status. Adds the energy of the current session, which is not yet in
    // the sessions. Without a shown status, the total stays empty as the other values.
    private void ApplyTotalConsumedEnergy()
    {
        _stateWrites.ThrowIfNotDraining();
        TotalConsumedEnergy = GetTotalConsumedEnergy(
            TotalConsumedEnergy,
            _hasAnswered ? _sessionEnergy : null,
            IsPluggedIn == true ? Session.AddedEnergy ?? 0 : 0);
    }

    // Cancels the write of the same number, so that it raises no change event and runs no change hook, also in a context without an equality
    // check.
    partial void OnSerialNumberChanging(ref string newValue, ref bool cancel) => cancel = newValue == SerialNumber;

    partial void OnSerialNumberChanged(string newValue)
    {
        // The next check would pause or resume as well, but the values are cleared and the service polls now.
        IsServing();
        _stateWrites.Drain();
    }

    // Also when the charger has resumed since it was queued, so that the values that stay do not depend on when the queue is drained: the
    // resume polls again. Each step runs also when the one before throws, so that no value stays shown without the reason.
    private void WritePause()
    {
        _stateWrites.ThrowIfNotDraining();
        try
        {
            ClearValues();
        }
        finally
        {
            try
            {
                Status = ServiceStatus.Stopped;
            }
            finally
            {
                StatusMessage = PausedMessage;
            }
        }
    }

    private void ClearValues()
    {
        _stateWrites.ThrowIfNotDraining();
        _hasAnswered = false;
        LastUpdated = null;
        ApplyStatus(null);
        TotalConsumedEnergy = null;
    }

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

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken = default)
    {
        SignalConfigurationChange();
        return Task.CompletedTask;
    }

    private void SignalConfigurationChange()
    {
        try { _configChangedSignal.Release(); }
        catch (SemaphoreFullException) { }

        // A check in a state write can find a resume after the service is disposed, and must not fail that write.
        catch (ObjectDisposedException) { }
    }

    public override void Dispose()
    {
        _configChangedSignal.Dispose();
        base.Dispose();
    }
}
