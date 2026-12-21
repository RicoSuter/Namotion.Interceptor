using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Networking;
using HomeBlaze.Abstractions.Sensors;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Devices.Luxtronik.Gating;
using Namotion.Devices.Luxtronik.Model;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Hosting;
using Namotion.Interceptor.Modbus.Client;
using Namotion.Interceptor.Registry;

namespace Namotion.Devices.Luxtronik;

/// <summary>
/// A Luxtronik 2.1 heat pump read through the Smart Home Interface (Modbus TCP, port 502). Read only.
/// </summary>
[Category("Climate")]
[Description("Luxtronik 2.1 heat pump (Alpha Innotec, Novelan) via the Smart Home Interface, read only")]
[DisplayName("Luxtronik heat pump")]
[SubjectIcon("HeatPump")]
[InterceptorSubject]
[System.Diagnostics.CodeAnalysis.SuppressMessage("SonarAnalyzer", "S1200", Justification = "A device root aggregates its function subjects and the capability interfaces it implements; splitting it would only spread the same dependencies across files.")]
public partial class LuxtronikHeatPump :
    BackgroundService,
    IPrivateContextConfigurator,
    IModbusDiscovery,
    IConfigurable,
    IPowerSensor,
    IThermalPowerSensor,
    IConnectionState,
    INetworkHost,
    ISoftwareState,
    IMonitoredService,
    ITitleProvider,
    IIconProvider,
    ILastUpdatedProvider
{
    /// <summary>
    /// The minimum <see cref="PollingInterval"/> in seconds; shorter intervals are raised to it.
    /// </summary>
    public const int MinimumPollingIntervalSeconds = 10;

    /// <summary>
    /// The maximum <see cref="PollingInterval"/> in seconds; longer intervals are lowered to it.
    /// </summary>
    public const int MaximumPollingIntervalSeconds = 3600;

    /// <summary>
    /// The minimum <see cref="ConnectRequestDelay"/> in milliseconds; 0 turns the pause off.
    /// </summary>
    public const int MinimumConnectRequestDelayMilliseconds = 0;

    /// <summary>
    /// The maximum <see cref="ConnectRequestDelay"/> in milliseconds; longer delays are lowered to it.
    /// </summary>
    public const int MaximumConnectRequestDelayMilliseconds = 1000;

    private const int UnknownFunctionMask = -1;

    private readonly ILogger<LuxtronikHeatPump> _logger;

    // Both signals are never disposed, because a late signal may still arrive during or after the disposal.
    private readonly SemaphoreSlim _configurationChanged = new(0, 1);

    // Wakes the status loop of the current source: its diagnostics changed, a poll completed or the configuration changed.
    private readonly SemaphoreSlim _statusCheckRequested = new(0, 1);

    // Written by the discovery on the source's thread, read by the status loop.
    private int _discoveredFunctionMask = UnknownFunctionMask;

    /// <summary>
    /// The running source, or null. This subject owns it for the duration of its own run: the start or the run loop
    /// starts it, and whichever of the run loop's restart and <see cref="StopAsync"/> takes it first stops and
    /// disposes it, so a loop that never ran or outlives a timed out stop still leaves nothing running.
    /// </summary>
    private ModbusSubjectClientSource? _source;

    /// <summary>Why the source the start tried to start failed, for the run loop to report and retry.</summary>
    private Exception? _startFailure;

    // Protects the controller from a hand-edited configuration that would poll it continuously; only tests lower it.
    internal TimeSpan MinimumPollingInterval { get; init; } = TimeSpan.FromSeconds(MinimumPollingIntervalSeconds);

    /// <summary>
    /// Gets how often <see cref="DiscoverAsync"/> ran.
    /// </summary>
    internal int DiscoveryCount { get; private set; }

    [Configuration]
    public partial string Name { get; set; }

    [Configuration]
    public partial string? HostAddress { get; set; }

    [Configuration]
    public partial int Port { get; set; }

    /// <summary>
    /// Gets or sets the interval between reads of the controller. Values below <see cref="MinimumPollingIntervalSeconds"/> are
    /// raised to it, values above <see cref="MaximumPollingIntervalSeconds"/> lowered to it.
    /// </summary>
    [Configuration]
    public partial TimeSpan PollingInterval { get; set; }

    /// <summary>
    /// Gets or sets the pause between requests while connecting (discovery and the initial load), limited to
    /// <see cref="MinimumConnectRequestDelayMilliseconds"/> and <see cref="MaximumConnectRequestDelayMilliseconds"/>
    /// milliseconds; polls are never paced.
    /// </summary>
    [Configuration]
    public partial TimeSpan ConnectRequestDelay { get; set; }

    [State(IsDiscrete = true)]
    public partial bool IsConnected { get; internal set; }

    /// <summary>
    /// Gets the connection status. A non-zero controller error number is reported in <see cref="StatusMessage"/> while the
    /// connection is healthy, and the status stays <see cref="ServiceStatus.Running"/>.
    /// </summary>
    [State(IsDiscrete = true)]
    public partial ServiceStatus Status { get; internal set; }

    [State]
    public partial string? StatusMessage { get; internal set; }

    [State]
    public partial DateTimeOffset? LastUpdated { get; internal set; }

    /// <summary>
    /// Gets the controller firmware, such as "3.92.3", read by the discovery on every connect.
    /// </summary>
    [State]
    public partial string? SoftwareVersion { get; internal set; }

    /// <summary>
    /// Gets the operating state of the heat pump as a whole.
    /// </summary>
    [State(Position = 10)]
    public partial LuxtronikOperatingStatus OperatingStatus { get; internal set; }

    /// <summary>
    /// Gets the temperatures of the heat pump itself.
    /// </summary>
    [State(Position = 11)]
    public partial LuxtronikTemperatures Temperatures { get; internal set; }

    /// <summary>
    /// Gets the power and energy totals.
    /// </summary>
    [State(Position = 12)]
    public partial LuxtronikEnergy Energy { get; internal set; }

    /// <summary>
    /// Gets the Smart Grid (EVU) signals.
    /// </summary>
    [State(Position = 13)]
    public partial LuxtronikSmartGrid SmartGrid { get; internal set; }

    /// <summary>
    /// Gets the electrical power consumption limit.
    /// </summary>
    [State(Position = 14)]
    public partial LuxtronikPowerConsumptionLimit PowerConsumptionLimit { get; internal set; }

    /// <summary>
    /// Gets which functions are active; the optional function subjects follow these flags.
    /// </summary>
    [State(Position = 15)]
    public partial LuxtronikFunctions Functions { get; internal set; }

    /// <summary>
    /// Gets heating.
    /// </summary>
    [State(Position = 20)]
    public partial LuxtronikHeating Heating { get; internal set; }

    /// <summary>
    /// Gets hot water.
    /// </summary>
    [State(Position = 21)]
    public partial LuxtronikHotWater HotWater { get; internal set; }

    /// <summary>
    /// Gets cooling, or <c>null</c> while its flag is clear.
    /// </summary>
    [State(Position = 22)]
    public partial LuxtronikCooling? Cooling { get; internal set; }

    /// <summary>
    /// Gets pool heating, or <c>null</c> while its flag is clear.
    /// </summary>
    [State(Position = 23)]
    public partial LuxtronikPool? Pool { get; internal set; }

    /// <summary>
    /// Gets solar, or <c>null</c> while its flag is clear.
    /// </summary>
    [State(Position = 24)]
    public partial LuxtronikSolar? Solar { get; internal set; }

    /// <summary>
    /// Gets the room control unit, or <c>null</c> while its flag is clear.
    /// </summary>
    [State(Position = 25)]
    public partial LuxtronikRoomControl? RoomControl { get; internal set; }

    /// <summary>
    /// Gets mixing circuit 1, or <c>null</c> while neither its heating nor its cooling flag is set.
    /// </summary>
    [State(Position = 26)]
    public partial LuxtronikMixingCircuit? MixingCircuit1 { get; internal set; }

    /// <summary>
    /// Gets mixing circuit 2, or <c>null</c> while neither its heating nor its cooling flag is set.
    /// </summary>
    [State(Position = 27)]
    public partial LuxtronikMixingCircuit? MixingCircuit2 { get; internal set; }

    /// <summary>
    /// Gets mixing circuit 3, or <c>null</c> while neither its heating nor its cooling flag is set.
    /// </summary>
    [State(Position = 28)]
    public partial LuxtronikMixingCircuit? MixingCircuit3 { get; internal set; }

    [Derived]
    [State(IsEstimated = true)]
    public decimal? Power => Energy.ElectricalPower;

    [Derived]
    [State(IsEstimated = true)]
    public decimal? TotalConsumedEnergy => Energy.TotalElectricalEnergy;

    [Derived]
    [State(IsEstimated = true)]
    public decimal? ThermalPower => Energy.ThermalPower;

    [Derived]
    [State(IsEstimated = true)]
    public decimal? TotalProducedThermalEnergy => Energy.TotalThermalEnergy;

    [Derived]
    [State]
    public string? AvailableSoftwareUpdate => null;

    [Derived]
    public string Title => string.IsNullOrEmpty(Name) ? "Luxtronik Heat Pump" : Name;

    public string IconName => "HeatPump";

    [Derived]
    public string? IconColor => IsConnected ? "Success" : null;

    public LuxtronikHeatPump(ILogger<LuxtronikHeatPump> logger)
    {
        _logger = logger;

        Name = string.Empty;
        HostAddress = null;
        Port = 502;
        PollingInterval = TimeSpan.FromSeconds(30);
        ConnectRequestDelay = TimeSpan.FromMilliseconds(100);

        IsConnected = false;
        Status = ServiceStatus.Stopped;
        StatusMessage = null;
        LastUpdated = null;
        SoftwareVersion = null;

        OperatingStatus = new LuxtronikOperatingStatus();
        Temperatures = new LuxtronikTemperatures();
        Energy = new LuxtronikEnergy();
        SmartGrid = new LuxtronikSmartGrid();
        PowerConsumptionLimit = new LuxtronikPowerConsumptionLimit();
        Functions = new LuxtronikFunctions();
        Heating = new LuxtronikHeating();
        HotWater = new LuxtronikHotWater();
        Cooling = null;
        Pool = null;
        Solar = null;
        RoomControl = null;
        MixingCircuit1 = null;
        MixingCircuit2 = null;
        MixingCircuit3 = null;
    }

    /// <summary>
    /// Reads the firmware version and active functions, creates or removes the optional function subjects, and excludes the registers the controller does not provide.
    /// </summary>
    public async Task DiscoverAsync(ModbusDiscoveryContext context, CancellationToken cancellationToken)
    {
        DiscoveryCount++;

        // A reconnect writes the new flags before publishing their mask, so the stale mask would restart the source meanwhile.
        Volatile.Write(ref _discoveredFunctionMask, UnknownFunctionMask);

        var functionMask = await LuxtronikDiscovery.DiscoverAsync(this, context, _logger, cancellationToken).ConfigureAwait(false);
        Volatile.Write(ref _discoveredFunctionMask, functionMask ?? UnknownFunctionMask);
    }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken)
    {
        // In this order, so the status loop it wakes finds the change.
        Signal(_configurationChanged);
        RequestStatusCheck();
        return Task.CompletedTask;
    }

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        _startFailure = null;
        // Started here rather than from the run loop, which the base start only schedules: the source registers in its
        // own start, and inside this one that registration counts towards startup completion.
        if (!string.IsNullOrWhiteSpace(HostAddress) && TryValidateConfiguration(out _))
        {
            _startFailure = await TryStartSourceAsync(cancellationToken).ConfigureAwait(false);
        }

        await base.StartAsync(cancellationToken).ConfigureAwait(false);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken).ConfigureAwait(false);

        // After the run loop has exited, and also for a loop that never ran because this stop landed first.
        await StopSourceAsync(cancellationToken).ConfigureAwait(false);

        IsConnected = false;
        Status = ServiceStatus.Stopped;
        StatusMessage = null;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var hostAddress = HostAddress;
            if (string.IsNullOrWhiteSpace(hostAddress))
            {
                // An edit can clear the address after the start read it, so the start's source may still run.
                Interlocked.Exchange(ref _startFailure, null);
                await StopSourceAsync(stoppingToken).ConfigureAwait(false);
                Status = ServiceStatus.Stopped;
                StatusMessage = "No host address configured";
                await WaitForConfigurationChangeAsync(Timeout.InfiniteTimeSpan, stoppingToken).ConfigureAwait(false);
                continue;
            }

            await RunSourceAsync(hostAddress, stoppingToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Mirrors the source diagnostics into <see cref="IsConnected"/>, <see cref="Status"/>, <see cref="StatusMessage"/>
    /// and <see cref="LastUpdated"/>. Disconnected reads as <see cref="ServiceStatus.Error"/> once the source reported an
    /// error, which stays set while it reconnects. While the connection is healthy, a non-zero controller error number is
    /// reported in <see cref="StatusMessage"/> and the status stays <see cref="ServiceStatus.Running"/>.
    /// </summary>
    internal void UpdateStatus(ModbusClientDiagnostics diagnostics)
    {
        IsConnected = diagnostics.IsOperational == true;
        LastUpdated = diagnostics.Polling.LastPollTime ?? LastUpdated;

        if (IsConnected)
        {
            var errorNumber = OperatingStatus.ErrorNumber;
            Status = ServiceStatus.Running;
            StatusMessage = errorNumber is > 0 ? $"Heat pump error {errorNumber}" : null;
        }
        else
        {
            var lastError = diagnostics.LastError;
            Status = lastError is null ? ServiceStatus.Starting : ServiceStatus.Error;
            StatusMessage = lastError?.Message ?? "Connecting...";
        }
    }

    /// <summary>
    /// Gets the configured <see cref="PollingInterval"/>, raised to <see cref="MinimumPollingInterval"/> and lowered to
    /// <see cref="MaximumPollingIntervalSeconds"/>.
    /// </summary>
    internal TimeSpan GetEffectivePollingInterval()
    {
        var maximum = TimeSpan.FromSeconds(MaximumPollingIntervalSeconds);
        return TimeSpan.FromTicks(Math.Clamp(PollingInterval.Ticks, MinimumPollingInterval.Ticks, maximum.Ticks));
    }

    /// <summary>
    /// Gets the configured <see cref="ConnectRequestDelay"/>, limited to its minimum and maximum.
    /// </summary>
    internal TimeSpan GetEffectiveConnectRequestDelay()
    {
        var minimum = TimeSpan.FromMilliseconds(MinimumConnectRequestDelayMilliseconds);
        var maximum = TimeSpan.FromMilliseconds(MaximumConnectRequestDelayMilliseconds);
        return TimeSpan.FromTicks(Math.Clamp(ConnectRequestDelay.Ticks, minimum.Ticks, maximum.Ticks));
    }

    /// <summary>
    /// Runs the source until a configuration edit, a function change or a failure asks for a new one, then stops it so
    /// that the next one never polls beside it. Returns without stopping it when the subject stops, whose own stop does.
    /// </summary>
    private async Task RunSourceAsync(string hostAddress, CancellationToken stoppingToken)
    {
        var failure = Interlocked.Exchange(ref _startFailure, null);
        if (failure is null && Volatile.Read(ref _source) is null)
        {
            if (!TryValidateConfiguration(out var configurationError))
            {
                _logger.LogError(configurationError, "Luxtronik heat pump {HostAddress} has an invalid configuration.", hostAddress);
                Status = ServiceStatus.Error;
                StatusMessage = configurationError.Message;
                await WaitForConfigurationChangeAsync(Timeout.InfiniteTimeSpan, stoppingToken).ConfigureAwait(false);
                return;
            }

            IsConnected = false;
            Status = ServiceStatus.Starting;
            StatusMessage = "Connecting...";
            failure = await TryStartSourceAsync(stoppingToken).ConfigureAwait(false);
        }

        if (failure is null && Volatile.Read(ref _source) is { } source)
        {
            failure = await MirrorSourceAsync(source, hostAddress, stoppingToken).ConfigureAwait(false);
        }

        if (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        await StopSourceAsync(stoppingToken).ConfigureAwait(false);

        if (failure is not null)
        {
            _logger.LogError(failure, "Luxtronik heat pump {HostAddress} failed.", hostAddress);
            Status = ServiceStatus.Error;
            StatusMessage = failure.Message;
            await WaitForConfigurationChangeAsync(GetEffectivePollingInterval(), stoppingToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Mirrors the source diagnostics, which are not tracked properties, into this device's state on every status check
    /// the source or a configuration edit requests, until the subject stops, a function change or a configuration edit
    /// asks for a new source. Returns what made the mirroring fail, or null.
    /// </summary>
    private async Task<Exception?> MirrorSourceAsync(ModbusSubjectClientSource source, string hostAddress, CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                UpdateStatus(source.Diagnostics);
                if (HaveFunctionsChanged(hostAddress) ||
                    await WaitForConfigurationChangeAsync(TimeSpan.Zero, stoppingToken).ConfigureAwait(false))
                {
                    return null;
                }

                await _statusCheckRequested.WaitAsync(stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopping: the subject's own stop stops the source.
        }
        catch (Exception exception)
        {
            return exception;
        }

        return null;
    }

    /// <summary>Creates and starts a source, and returns why it failed, having stopped and disposed it, or null.</summary>
    private async Task<Exception?> TryStartSourceAsync(CancellationToken cancellationToken)
    {
        // Discards the previous source's discovery, whose mismatch with the polled flags would restart this source again.
        Volatile.Write(ref _discoveredFunctionMask, UnknownFunctionMask);

        try
        {
            var source = this.CreateModbusClientSource(CreateConfiguration(), _logger);

            // Before the start, so the status loop sees the connect and the initial load.
            source.Diagnostics.Changed += RequestStatusCheck;
            source.PollCompleted += RequestStatusCheck;
            Volatile.Write(ref _source, source);
            await source.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            await StopSourceAsync(CancellationToken.None).ConfigureAwait(false);
            return exception;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            // Published after a stop that already took the previous source, which only a timed out stop leaves running.
            await StopSourceAsync(CancellationToken.None).ConfigureAwait(false);
        }

        return null;
    }

    /// <summary>
    /// Stops and disposes the source, if this caller takes it. A canceled token cuts the source's own stop short; the
    /// dispose still runs.
    /// </summary>
    private async Task StopSourceAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _source, null) is not { } source)
        {
            return;
        }

        source.Diagnostics.Changed -= RequestStatusCheck;
        source.PollCompleted -= RequestStatusCheck;

        try
        {
            await source.StopAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The caller's deadline, not a failure of the source.
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Failed to stop the Modbus source of {HeatPump}.", Title);
        }

        try
        {
            await source.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Failed to dispose the Modbus source of {HeatPump}.", Title);
        }

        IsConnected = false;
    }

    /// <summary>The running source. Test only.</summary>
    internal ModbusSubjectClientSource? Source => Volatile.Read(ref _source);

    private ModbusClientConfiguration CreateConfiguration()
    {
        return new ModbusClientConfiguration
        {
            Host = HostAddress ?? string.Empty,
            Port = Port,
            PollingInterval = GetEffectivePollingInterval(),
            ConnectRequestDelay = GetEffectiveConnectRequestDelay()
        };
    }

    /// <summary>
    /// Validates the configuration before a source is created, so that one only an edit can fix is reported as such
    /// rather than as a failure that is retried.
    /// </summary>
    private bool TryValidateConfiguration([NotNullWhen(false)] out ArgumentException? error)
    {
        try
        {
            CreateConfiguration().Validate();
            error = null;
            return true;
        }
        catch (ArgumentException exception)
        {
            error = exception;
            return false;
        }
    }

    /// <summary>
    /// Gets whether the polled <see cref="Functions"/> differ, in a flag of <see cref="LuxtronikGating.DiscoveryFunctionMask"/>,
    /// from the flags the last discovery read, which excluded the registers of the inactive functions. <c>false</c> until
    /// both are known.
    /// </summary>
    private bool HaveFunctionsChanged(string hostAddress)
    {
        var discoveredMask = Volatile.Read(ref _discoveredFunctionMask);

        if (discoveredMask == UnknownFunctionMask || Functions.GetFunctionMask() is not { } polledMask)
        {
            return false;
        }

        // The final re-read drops a comparison against a mask a discovery replaced while the flags were read.
        var changedMask = (polledMask ^ discoveredMask) & LuxtronikGating.DiscoveryFunctionMask;
        if (changedMask == 0 || Volatile.Read(ref _discoveredFunctionMask) != discoveredMask)
        {
            return false;
        }

        _logger.LogInformation(
            "Luxtronik {HostAddress} changed its active functions ({ChangedFunctions}); discovering its registers again.",
            hostAddress, LuxtronikGating.GetFunctionNames(changedMask));
        return true;
    }

    private void RequestStatusCheck() => Signal(_statusCheckRequested);

    private static void Signal(SemaphoreSlim signal)
    {
        try
        {
            signal.Release();
        }
        catch (SemaphoreFullException)
        {
            // Already signaled and not yet consumed, which covers this one.
        }
    }

    private async Task<bool> WaitForConfigurationChangeAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        try
        {
            return await _configurationChanged.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    void IPrivateContextConfigurator.ConfigureContext(IInterceptorSubjectContext context)
    {
        // The discovery and the register resolver read the registry, so running alone needs one too.
        context.WithRegistry();
    }
}
