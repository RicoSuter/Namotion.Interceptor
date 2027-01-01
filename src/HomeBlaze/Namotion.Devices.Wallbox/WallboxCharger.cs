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

// What a poll needs of the status that it has applied, to read the sessions.
using AppliedStatus = (Namotion.Devices.Wallbox.Model.ChargerConfiguration? Configuration, bool? IsPluggedIn);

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
    //   holds. The drain that the command starts on the thread pool can apply its status after the service stopped, so WriteStatus drops a
    //   status that arrives after a write of the Stopped status (_isStopped).
    // - The first request takes the serial number, and the instance serves only that number: it cannot show another charger without values of
    //   the former one, so a new number creates it again (RecreateOnChange), and OnSerialNumberChanging refuses a change after the first
    //   request. The hook and the first request decide under _serialNumberLock, so that the hook sees the request and throws, or the request
    //   takes the number that is stored. A write whose hook ran before the first request can still store its number after it, so
    //   OnSerialNumberChanged checks again under the lock and sets the number of the requests back, and so does WriteStatus, because a write
    //   that throws after its store does not run OnSerialNumberChanged.

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<WallboxCharger> _logger;
    private readonly SemaphoreSlim _configChangedSignal = new(0, 1);
    private readonly SemaphoreSlim _requestLock = new(1, 1);
    private readonly StateWriteQueue _stateWrites;

    // Guards _requestedSerialNumber. Only fields are touched while it is held.
    private readonly Lock _serialNumberLock = new();

    // The number that the requests go to, null before the first request.
    private string? _requestedSerialNumber;

    private volatile WallboxClient? _client;

    // Used by the polling loop only.
    private WallboxSessionEnergyReader _sessionEnergyReader = new(TimeProvider.System);

    // State writes only.
    private decimal? _sessionEnergy;

    // State writes only. Whether the cloud has ended the session of the last applied status.
    private bool _isSessionFinished;

    // Whether the shown values come from a status, which a command requires. Written by the state writes.
    private volatile bool _hasAnswered;

    // State writes only. Set by a write of the Stopped status and cleared by the write of the Starting status.
    private bool _isStopped;

    // Configuration

    [Configuration]
    public partial string Name { get; set; }

    [Configuration]
    public partial string Email { get; set; }

    [Configuration(IsSecret = true)]
    public partial string Password { get; set; }

    /// <summary>
    /// Gets or sets the serial number of the charger. It can change only until the first request of the charger to the cloud starts, such as
    /// while the charger is loaded or set up, or while it is empty, because a charger without a number sends no request. Once that request
    /// has started, also if it fails (for example at the sign-in), setting another number throws an <see cref="InvalidOperationException"/>
    /// and the number stays, so another charger is added as a new charger. Setting the same number changes nothing.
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

    private const string NotConnectedMessage = "The charger is not connected.";

    internal const string SerialNumberChangeMessage =
        "The serial number of a charger cannot change once its first request has started; add another charger instead.";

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
        ThrowIfTakesNoCommands();
        await RunRequestAsync(async () =>
        {
            ThrowIfNotAnswered();
            var serialNumber = TakeSerialNumber();

            // Not refused while IsConnected is false: it stays false until the next successful poll, also when the cloud is reachable again.
            var client = _client ?? throw new InvalidOperationException(NotConnectedMessage);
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

            try
            {
                await ReadStatusAsync(client, serialNumber, applied: null, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(exception, "Wallbox {SerialNumber} accepted a command, but reading its status afterwards failed", serialNumber);
            }
        }, cancellationToken).ConfigureAwait(false);

        _ = Task.Run(_stateWrites.Drain, CancellationToken.None);
    }

    // On the thread of the caller. A command checks again under the request lock.
    private void ThrowIfTakesNoCommands()
    {
        ThrowIfNotAnswered();
        if (_client is null)
        {
            throw new InvalidOperationException(NotConnectedMessage);
        }
    }

    // On the thread of the caller, and again under the request lock.
    private void ThrowIfNotAnswered()
    {
        if (!_hasAnswered)
        {
            // The field and not the property, whose read under the request lock could wait for the lock of the subject, which the caller can hold.
            throw new InvalidOperationException(
                $"The command was not sent, because the charger {Volatile.Read(ref _SerialNumber)} has not answered yet.");
        }
    }

    // Under the request lock. The first call takes the stored number for every request.
    private string TakeSerialNumber()
    {
        lock (_serialNumberLock)
        {
            // The field and not the property, whose read can take the lock of the subject, which the caller can hold.
            return _requestedSerialNumber ??= Volatile.Read(ref _SerialNumber);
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

    /// <inheritdoc />
    /// <remarks>
    /// The current is checked first: a current that is out of range or not a whole number of amperes throws
    /// <see cref="ArgumentOutOfRangeException"/> also while the charger takes no command.
    /// </remarks>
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

    [Operation(Title = "Set ICP Max Current", RequiresConfirmation = true, RequiresAdministration = true)]
    [Category("Charging")]
    public Task SetIcpMaxCurrentAsync(int amperes, CancellationToken cancellationToken) =>
        SendCommandAsync((client, serialNumber) => client.SetIcpMaxCurrentAsync(serialNumber, amperes, cancellationToken), cancellationToken);

    [Operation(Title = "Set Eco-Smart Mode")]
    [Category("Energy")]
    public Task SetEcoSmartAsync(WallboxEcoSmartMode mode, CancellationToken cancellationToken) =>
        SendCommandAsync((client, serialNumber) => client.SetEcoSmartAsync(serialNumber, mode, cancellationToken), cancellationToken);

    [Operation(Title = "Reboot", RequiresConfirmation = true, RequiresAdministration = true)]
    [Category("Device")]
    public Task RebootAsync(CancellationToken cancellationToken) =>
        SendCommandAsync((client, serialNumber) => client.RebootAsync(serialNumber, cancellationToken), cancellationToken);

    [Operation(Title = "Update Firmware", RequiresConfirmation = true, RequiresAdministration = true)]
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
        ThrowIfTakesNoCommands();
        if (ChargerStatus == WallboxChargerStatus.Paused)
            await ResumeChargingAsync(cancellationToken).ConfigureAwait(false);
        else
            await UnlockChargePortAsync(cancellationToken).ConfigureAwait(false);
    }

    [Operation(Title = "Lock Charge Port")]
    [Category("Lock")]
    public async Task LockChargePortAsync(CancellationToken cancellationToken)
    {
        // Also where it sends nothing, so that it does not succeed while the charger takes no commands.
        ThrowIfTakesNoCommands();

        // Resume charging to re-engage the connector latch
        if (ChargerStatus == WallboxChargerStatus.Paused)
            await ResumeChargingAsync(cancellationToken).ConfigureAwait(false);
    }

    [Operation(Title = "Unlock Charge Port", RequiresConfirmation = true)]
    [Category("Lock")]
    public async Task UnlockChargePortAsync(CancellationToken cancellationToken)
    {
        ThrowIfTakesNoCommands();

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
                // The wait consumes the signal of a configuration change, so the client with the former credentials is dropped here, which also
                // refuses commands meanwhile.
                ResetConnection();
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

                // Kept across retries, so that a retry uses the sign-in of this client. A configuration change sets it to null.
                _client ??= new WallboxClient(_httpClientFactory, Email, Password);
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

                try
                {
                    if (await _configChangedSignal.WaitAsync(RetryInterval, stoppingToken))
                    {
                        ResetConnection();
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        // Before the write, so that a command after the stop sends nothing.
        _client = null;
        PostServiceStatus(ServiceStatus.Stopped, null);
    }

    // Stopped shows the charger disconnected with its last values. A caller of Stopped drops the client first, so that commands are refused.
    private void PostServiceStatus(ServiceStatus status, string? message) => _stateWrites.Post(() =>
    {
        _isStopped = status == ServiceStatus.Stopped;
        if (_isStopped)
        {
            WriteDisconnected();
        }

        Status = status;
        StatusMessage = message;
    });

    private void WriteFailure(string message)
    {
        _stateWrites.ThrowIfNotDraining();
        WriteDisconnected();
        Status = ServiceStatus.Error;
        StatusMessage = message;
    }

    private void WriteDisconnected()
    {
        _stateWrites.ThrowIfNotDraining();
        IsConnected = false;
        WriteCombinedStates(WallboxStatusMapper.MapCombinedStates(isConnected: false, ChargerStatus, IsLocked, IsEcoSmartEnabled, IsPluggedIn, IsCharging));
    }

    // After a configuration change, so that the next poll creates a client with the new credentials and reads the sessions again.
    private void ResetConnection()
    {
        _client = null;
        _sessionEnergyReader.Reset();
        _stateWrites.Post(() =>
        {
            _sessionEnergy = null;
            TotalConsumedEnergy = null;
        });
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
                    ResetConnection();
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

            // A failure, which the poll has queued itself, is thrown to the caller, which waits the retry interval before it polls again.
            await PollAsync(stoppingToken);
        }
    }

    // For tests only. Applies a status that no request has read, as a state write: on this thread, unless another thread is applying the state
    // writes.
    internal void PostStatus(ChargerStatusResponse? status) => _stateWrites.Post(() => ApplyStatus(status));

    // Null means that there is no status, as before the first one: every value is then unknown and the charger is not connected.
    private WallboxStatusValues ApplyStatus(ChargerStatusResponse? status)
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
        _isSessionFinished = values.IsSessionFinished;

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

        return values;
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

    // Returns once the status is applied, and throws when reading or applying it failed, after it has queued the failure.
    internal async Task PollAsync(CancellationToken cancellationToken)
    {
        if (_client is not { } client)
        {
            return;
        }

        var serialNumber = string.Empty;
        var applied = new TaskCompletionSource<AppliedStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await RunRequestAsync(async () =>
            {
                serialNumber = TakeSerialNumber();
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
        AppliedStatus status;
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

        if (status.Configuration is not { GroupId: > 0, ChargerId: > 0 } configuration)
        {
            return;
        }

        // Not while the request lock is held, because it can take long and a command must not wait for it. Unknown, as for an offline charger,
        // counts as a running session, so that the former year is not taken as complete too early.
        var hasRunningSession = status.IsPluggedIn != false;
        await ReadSessionEnergyAsync(client, configuration, hasRunningSession, cancellationToken);
    }

    // Under the request lock. Completes applied with the status once it is applied, and with the exception when applying it failed.
    private async Task ReadStatusAsync(
        WallboxClient client, string serialNumber, TaskCompletionSource<AppliedStatus>? applied, CancellationToken cancellationToken)
    {
        var requestedAt = DateTimeOffset.UtcNow;
        var status = await client.GetChargerStatusAsync(serialNumber, cancellationToken);
        _stateWrites.Enqueue(() => WriteStatus(serialNumber, requestedAt, status, applied));
    }

    private void WriteStatus(
        string serialNumber, DateTimeOffset requestedAt, ChargerStatusResponse status, TaskCompletionSource<AppliedStatus>? applied)
    {
        _stateWrites.ThrowIfNotDraining();
        WallboxStatusValues values;
        try
        {
            // A write that passed OnSerialNumberChanging before the first request and failed after its store has not set the number back.
            if (SerialNumber != serialNumber)
            {
                SerialNumber = serialNumber;
            }

            // The status of a command that completed after the service stopped: the charger stays disconnected with its last values.
            if (_isStopped)
            {
                applied?.SetResult((null, null));
                return;
            }

            _hasAnswered = true;
            values = ApplyStatus(status);
            ApplyTotalConsumedEnergy();
            LastUpdated = requestedAt;
        }
        catch (Exception exception)
        {
            WriteStatusFailure(serialNumber, exception, applied);
            return;
        }

        applied?.SetResult((status.ConfigData, values.IsPluggedIn));
    }

    // Each step runs also when the one before throws, because the caller of a poll relies on the failure being written.
    private void WriteStatusFailure(string serialNumber, Exception exception, TaskCompletionSource<AppliedStatus>? applied)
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
            if (await _sessionEnergyReader.ReadAsync(client, configuration, hasRunningSession, cancellationToken) is { } energy)
            {
                _stateWrites.Enqueue(() =>
                {
                    _sessionEnergy = energy;
                    ApplyTotalConsumedEnergy();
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
    // the sessions. A finished session adds nothing, because the next read can list it while the status still shows the vehicle, and the
    // total, which never goes down, would count it twice. Without a shown status, the total stays empty as the other values.
    private void ApplyTotalConsumedEnergy()
    {
        _stateWrites.ThrowIfNotDraining();
        TotalConsumedEnergy = GetTotalConsumedEnergy(
            TotalConsumedEnergy,
            _hasAnswered ? _sessionEnergy : null,
            IsPluggedIn == true && !_isSessionFinished ? Session.AddedEnergy ?? 0 : 0);
    }

    partial void OnSerialNumberChanging(ref string newValue, ref bool cancel)
    {
        // Cancels the write of the same number, so that it raises no change event and runs no change hook, also in a context without an
        // equality check, and so that reloading an unchanged configuration does not throw.
        if (newValue == SerialNumber)
        {
            cancel = true;
            return;
        }

        lock (_serialNumberLock)
        {
            // The number of the requests is allowed, so that OnSerialNumberChanged can set it back.
            if (_requestedSerialNumber is not null && newValue != _requestedSerialNumber)
            {
                throw new InvalidOperationException(SerialNumberChangeMessage);
            }
        }
    }

    partial void OnSerialNumberChanged(string newValue)
    {
        string? requestedSerialNumber;
        lock (_serialNumberLock)
        {
            requestedSerialNumber = _requestedSerialNumber;
        }

        // This write passed OnSerialNumberChanging before the first request took the number, and stored after it. Outside the lock, because
        // the write runs the change observers.
        if (requestedSerialNumber is not null && newValue != requestedSerialNumber)
        {
            SerialNumber = requestedSerialNumber;
            throw new InvalidOperationException(SerialNumberChangeMessage);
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
        try { _configChangedSignal.Release(); }
        catch (SemaphoreFullException) { }
        return Task.CompletedTask;
    }
}
