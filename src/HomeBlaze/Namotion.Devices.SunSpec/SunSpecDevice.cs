using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Networking;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Devices.SunSpec.Blocks;
using Namotion.Devices.SunSpec.Blocks.Definitions;
using Namotion.Devices.SunSpec.Discovery;
using Namotion.Devices.SunSpec.Models;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Hosting;
using Namotion.Interceptor.Modbus;
using Namotion.Interceptor.Modbus.Client;
using Namotion.Interceptor.Registry;

namespace Namotion.Devices.SunSpec;

/// <summary>
/// A SunSpec device (inverter, meter, storage) read over Modbus TCP. Discovers the model chain of every configured
/// unit ID on each connect, and again periodically while a configured unit is missing. Read only.
/// </summary>
[Category("Energy")]
[Description("SunSpec device (inverter, meter, storage) via Modbus TCP, read only")]
[DisplayName("SunSpec device")]
[SubjectIcon("SolarPower")]
[InterceptorSubject]
[System.Diagnostics.CodeAnalysis.SuppressMessage("SonarAnalyzer", "S1200", Justification = "A device root aggregates its function subjects and the capability interfaces it implements; splitting it would only spread the same dependencies across files.")]
public partial class SunSpecDevice :
    BackgroundService,
    IPrivateContextConfigurator,
    IModbusDiscovery,
    IConfigurable,
    IConnectionState,
    INetworkHost,
    IMonitoredService,
    ITitleProvider,
    IIconProvider,
    ILastUpdatedProvider
{
    /// <summary>
    /// The minimum <see cref="PollingInterval"/> in seconds; shorter intervals are raised to it.
    /// </summary>
    public const int MinimumPollingIntervalSeconds = 1;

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

    // Bridges the ID and length registers between models and pad registers; a SunSpec map is contiguous.
    internal const int MaximumRegisterGap = 2;

    private static readonly TimeSpan MaximumRediscoveryInterval = TimeSpan.FromHours(1);

    /// <summary>
    /// How much longer than the value expiry a source may deliver no data before it ends. The value expiry is often a
    /// multiple of the polling interval, so without it a poll that recovers at the last moment would be cut off.
    /// </summary>
    internal static readonly TimeSpan NoDataMargin = TimeSpan.FromSeconds(2);

    private readonly ILogger<SunSpecDevice> _logger;

    // Both signals are never disposed, because a late signal may still arrive during or after the disposal.
    private readonly SemaphoreSlim _configurationChanged = new(0, 1);

    // Wakes the status loop of the current source: its diagnostics changed, a poll completed, a deadline passed or the
    // configuration changed.
    private readonly SemaphoreSlim _statusCheckRequested = new(0, 1);

    private readonly SunSpecDefinitionDirectory _definitionDirectory = new();
    private readonly SunSpecBlockDefinitionDirectory _blockDefinitionDirectory = new();

    // Set before a source starts; read by its discovery on the source's thread.
    private byte[] _unitIds = [];
    private SunSpecModelCatalog _catalog = SunSpecModelCatalog.Empty;
    private TimeSpan _initialRediscoveryInterval;
    private bool _isPlannedRediscovery;

    // Set before a source starts, so a configuration edit applies only through the restart it signals; read by the run loop.
    private ModbusClientConfiguration _sourceConfiguration = new() { Host = string.Empty };
    private TimeSpan _valueExpiry;

    /// <summary>
    /// The running source, or null. This subject owns it for the duration of its own run: the start or the run loop
    /// starts it, and whichever of the run loop's restart and <see cref="StopAsync"/> takes it first stops and
    /// disposes it, so a loop that never ran or outlives a timed out stop still leaves nothing running.
    /// </summary>
    private ModbusSubjectClientSource? _source;

    /// <summary>Why the source the start tried to start failed, for the run loop to report and retry.</summary>
    private Exception? _startFailure;

    // Written by a discovery, read by the next one; reset on a configuration change.
    private HashSet<byte> _missingUnitIds = [];

    // The blocks switched off until their configuration or definition changes; in memory only, so a restart of the
    // application probes them again. Written and read by the discovery on the source's thread; replaced before the next
    // source starts.
    private Dictionary<(byte UnitId, string Name), SunSpecBlockState> _blockStates = [];

    // The configured endpoint _blockStates were found on; another endpoint may be another device.
    private (string? HostAddress, int Port) _blockStatesEndpoint;

    // Written by the discovery, read by the status loop: false while a discovery replaces model subjects, whose
    // polled model IDs would otherwise look like a chain change.
    private bool _isChainGuardArmed;

    // Written by the discovery, read by the status loop.
    private string? _discoveryStatusMessage;
    private bool _hasMissingParts;
    private long _lastDiscoveryTimestamp;
    private long _rediscoveryIntervalTicks;

    // Written and read by the run loop; tests read it through ReconnectBackOffDelay.
    private long _reconnectBackOffDelayTicks;

    // The poll time the current source reported once its initial load completed, and whether it was read yet, and when
    // the source started; reset when a source starts, otherwise run loop only.
    private DateTimeOffset? _pollTimeAtInitialLoad;
    private bool _hasPollTimeAtInitialLoad;
    private long _sourceStartTimestamp;

    private int _discoveryCount;

    // The last poll time with data that the run loop saw, and when it saw it; run loop only.
    private DateTimeOffset? _lastPollTime;
    private long _lastDataTimestamp;

    // Written by the run loop and by a discovery that finds no unit, read by the run loop and tests. Set under
    // _unclearedValuesLock together with the check for a unit, so a poll observed late cannot set it after a discovery
    // that found no unit cleared it.
    private bool _hasUnclearedValues;
    private readonly Lock _unclearedValuesLock = new();

    /// <summary>
    /// Why a source stopped, which decides how the next one starts.
    /// </summary>
    internal enum SourceRestart
    {
        ConfigurationChanged,
        Failed,
        ChainChanged,
        Rediscovery,

        // A failure the source reported, other than an invalid mapping: reconnect after a growing delay.
        Unreachable,

        // No data for the value expiry and NoDataMargin since the later of the source's start and the last data:
        // reconnect after a growing delay, like Unreachable.
        NoData
    }

    /// <summary>
    /// The longest reconnect back-off delay.
    /// </summary>
    internal static readonly TimeSpan MaximumReconnectBackOffDelay = TimeSpan.FromMinutes(10);

    // Protects a device from a hand-edited configuration that would poll it continuously; only tests lower it.
    internal TimeSpan MinimumPollingInterval { get; init; } = TimeSpan.FromSeconds(MinimumPollingIntervalSeconds);

    /// <summary>
    /// Gets or sets the first interval between discoveries while a configured unit is missing or a block is pending; the
    /// effective polling interval applies when it is longer. Only tests lower it.
    /// </summary>
    internal TimeSpan MinimumRediscoveryInterval { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Gets or sets how long a request may take before it counts as not answered. Only tests lower it.
    /// </summary>
    internal TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Gets or sets the first reconnect back-off delay, 10 seconds. Only tests lower it.
    /// </summary>
    internal TimeSpan MinimumReconnectBackOffDelay { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Gets the last reconnect back-off delay, after a failure the source reported or a source that delivered no data;
    /// zero until then, and again once a source read data after its initial load or the configuration changed.
    /// </summary>
    internal TimeSpan ReconnectBackOffDelay => TimeSpan.FromTicks(Volatile.Read(ref _reconnectBackOffDelayTicks));

    /// <summary>
    /// Gets or sets the delay before reconnecting after a planned rediscovery, which gives a device that accepts a single
    /// client time to release the previous connection. Only tests change it.
    /// </summary>
    internal TimeSpan RediscoveryReconnectDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Gets or sets the clock of the device's deadlines: the value expiry, the reconnect delays and the rediscovery
    /// interval. The Modbus source runs in real time. Only tests replace it.
    /// </summary>
    internal TimeProvider Clock { get; set; } = TimeProvider.System;

    /// <summary>
    /// Gets or sets the shortest time without data after which the polled values are cleared (see
    /// <see cref="GetValueExpiry"/>). Only tests lower it.
    /// </summary>
    internal TimeSpan MinimumValueExpiry { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Gets whether no polled value is left to clear: before the first poll that read data, and after the values were
    /// cleared until a poll reads data again.
    /// </summary>
    internal bool AreValuesCleared => !Volatile.Read(ref _hasUnclearedValues);

    /// <summary>
    /// Gets whether a Modbus source exists: from its start until it is stopped, before the reconnect delay.
    /// </summary>
    internal bool HasSource => Volatile.Read(ref _source) is not null;

    /// <summary>
    /// Gets the validated blocks of the current source, each with its effective unit ID. Set before a source starts.
    /// </summary>
    internal SunSpecBlockConfiguration[] BlockConfigurations { get; private set; } = [];

    /// <summary>
    /// Gets the block definitions of the current source: the built-in ones overridden by the definitions folder. Set before a source starts.
    /// </summary>
    internal IReadOnlyDictionary<string, SunSpecBlockDefinition> BlockDefinitions { get; private set; } = SunSpecBlockDefinitions.GetBuiltIn();

    /// <summary>
    /// Gets how often <see cref="DiscoverAsync"/> started.
    /// </summary>
    internal int DiscoveryCount => Volatile.Read(ref _discoveryCount);

    [Configuration]
    public partial string Name { get; set; }

    [Configuration]
    public partial string? HostAddress { get; set; }

    [Configuration]
    public partial int Port { get; set; }

    /// <summary>
    /// Gets or sets the Modbus unit IDs to discover, each between 1 and 247.
    /// </summary>
    [Configuration]
    public partial int[] UnitIds { get; set; }

    /// <summary>
    /// Gets or sets the interval between reads, limited to <see cref="MinimumPollingIntervalSeconds"/> and
    /// <see cref="MaximumPollingIntervalSeconds"/>.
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

    /// <summary>
    /// Gets or sets the folder with additional SunSpec model definitions (SunSpec JSON) for models without a built-in
    /// class. A relative path starts at the data directory; <c>null</c> means "SunSpec/Models" in the data directory.
    /// </summary>
    [Configuration]
    public partial string? ModelDefinitionsPath { get; set; }

    /// <summary>
    /// Gets or sets whether discovery logs the raw registers of every model as a JSON fixture.
    /// </summary>
    [Configuration]
    public partial bool IsRegisterDumpEnabled { get; set; }

    /// <summary>
    /// Gets or sets the vendor blocks to read next to the SunSpec chain. Empty means none; nothing outside the chain is
    /// read unless it is configured here.
    /// </summary>
    [Configuration]
    public partial SunSpecBlockConfiguration[] Blocks { get; set; }

    /// <summary>
    /// Gets the known blocks that fit the discovered devices and are not configured. Nothing is read for them.
    /// </summary>
    public partial SunSpecBlockSuggestion[] SuggestedBlocks { get; internal set; }

    [State(IsDiscrete = true)]
    public partial bool IsConnected { get; internal set; }

    [State(IsDiscrete = true)]
    public partial ServiceStatus Status { get; internal set; }

    [State]
    public partial string? StatusMessage { get; internal set; }

    [State]
    public partial DateTimeOffset? LastUpdated { get; internal set; }

    /// <summary>
    /// Gets the discovered units by unit ID.
    /// </summary>
    public partial Dictionary<int, SunSpecUnit> Units { get; internal set; }

    [Derived]
    public string Title => string.IsNullOrEmpty(Name) ? "SunSpec Device" : Name;

    public string IconName => "SolarPower";

    [Derived]
    public string? IconColor => IsConnected ? "Success" : null;

    public SunSpecDevice(ILogger<SunSpecDevice> logger)
    {
        _logger = logger;

        Name = string.Empty;
        HostAddress = null;
        Port = 502;
        UnitIds = [1];
        PollingInterval = TimeSpan.FromSeconds(10);
        ConnectRequestDelay = TimeSpan.FromMilliseconds(100);
        ModelDefinitionsPath = null;
        IsRegisterDumpEnabled = false;
        Blocks = [];
        SuggestedBlocks = [];

        IsConnected = false;
        Status = ServiceStatus.Stopped;
        StatusMessage = null;
        LastUpdated = null;
        Units = new Dictionary<int, SunSpecUnit>();
    }

    /// <summary>
    /// Walks the model chain of every configured unit ID, creates or keeps the model subjects, excludes registers
    /// beyond a model's reported length, and probes the configured blocks, of which only those that answered are polled.
    /// </summary>
    public async Task DiscoverAsync(ModbusDiscoveryContext context, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _discoveryCount);
        Volatile.Write(ref _isChainGuardArmed, false);

        var (units, missingMarkerCauses) = await DiscoverUnitsAsync(context, cancellationToken).ConfigureAwait(false);
        var unitStatusMessage = SunSpecDiscoveryStatus.GetStatusMessage(_unitIds, units, missingMarkerCauses);

        var haveFoundUnitsChanged = !SunSpecDiscovery.HaveSameUnitIds(Units, units);
        if (!SunSpecDiscovery.HaveSameUnits(Units, units))
        {
            Units = units;
        }

        // No unit is left whose values could look current, so a source that polls nothing is not ended for it.
        if (units.Count == 0)
        {
            lock (_unclearedValuesLock)
            {
                Volatile.Write(ref _hasUnclearedValues, false);
            }
        }

        SunSpecDiscovery.CompleteModels(units.Values, context);
        foreach (var unit in units.Values)
        {
            SunSpecBlockDiscovery.UpdateBlocks(unit, BlockConfigurations, BlockDefinitions);
        }

        try
        {
            await SunSpecBlockDiscovery.ProbeAsync(units.Values, _blockStates, context, MaximumRegisterGap, _logger, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // The status during the reconnect delay names the block the device did not answer.
            Volatile.Write(ref _discoveryStatusMessage, JoinMessages(unitStatusMessage, SunSpecBlockDiscovery.GetStatusMessage(units.Values)));
            throw;
        }

        var suggestions = SunSpecBlockSuggestions.Get(units.Values, BlockConfigurations, BlockDefinitions);
        if (!suggestions.SequenceEqual(SuggestedBlocks))
        {
            SuggestedBlocks = suggestions;
        }

        var suggestionMessage = suggestions.Length switch { 0 => null, 1 => "1 known block available", _ => $"{suggestions.Length} known blocks available" };

        _missingUnitIds = _unitIds.Where(unitId => !units.ContainsKey(unitId)).ToHashSet();
        var rediscoveryInterval = GetNextRediscoveryInterval(
            TimeSpan.FromTicks(Volatile.Read(ref _rediscoveryIntervalTicks)), _initialRediscoveryInterval, _isPlannedRediscovery, haveFoundUnitsChanged);

        // A reconnect of the same source discovers again, which is not a planned rediscovery.
        _isPlannedRediscovery = false;

        Volatile.Write(ref _rediscoveryIntervalTicks, rediscoveryInterval.Ticks);
        Volatile.Write(ref _discoveryStatusMessage, JoinMessages(unitStatusMessage, SunSpecBlockDiscovery.GetStatusMessage(units.Values), suggestionMessage));
        // A block left pending by busy answers is probed again by the rediscovery, like a missing unit is searched again.
        var hasPendingBlocks = units.Values.Any(unit => unit.Blocks.Values.Any(block => block.State == SunSpecBlockState.Pending));
        Volatile.Write(ref _hasMissingParts, _missingUnitIds.Count > 0 || hasPendingBlocks);
        Volatile.Write(ref _lastDiscoveryTimestamp, Clock.GetTimestamp());
        Volatile.Write(ref _isChainGuardArmed, true);
    }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken)
    {
        // In this order, so the status loop it wakes finds the change.
        Signal(_configurationChanged);
        RequestStatusCheck();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Validates the configured unit IDs: at least one, each between 1 and 247; repeated IDs are used once.
    /// </summary>
    internal static bool TryGetUnitIds(int[]? configured, out byte[] unitIds, out string? error)
    {
        unitIds = [];
        if (configured is null || configured.Length == 0)
        {
            error = "No unit IDs configured";
            return false;
        }

        if (configured.Any(unitId => unitId is < 1 or > 247))
        {
            error = "Unit IDs must be between 1 and 247";
            return false;
        }

        unitIds = configured.Distinct().Select(unitId => (byte)unitId).ToArray();
        error = null;
        return true;
    }

    /// <summary>
    /// Gets the folder of additional model definitions, or <c>null</c> when none is configured and there is no data directory.
    /// </summary>
    internal string? GetModelDefinitionsDirectory()
    {
        var dataDirectory = ((IInterceptorSubject)this).Context.TryGetService<IDataDirectoryProvider>()?.DataDirectory;
        var path = ModelDefinitionsPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            return dataDirectory is null ? null : Path.Combine(dataDirectory, "SunSpec", "Models");
        }

        return dataDirectory is null ? Path.GetFullPath(path) : Path.GetFullPath(path, dataDirectory);
    }

    private async Task<(Dictionary<int, SunSpecUnit> Units, Dictionary<byte, string> MissingMarkerCauses)> DiscoverUnitsAsync(
        ModbusDiscoveryContext context, CancellationToken cancellationToken)
    {
        var units = new Dictionary<int, SunSpecUnit>();
        var missingMarkerCauses = new Dictionary<byte, string>();
        foreach (var unitId in _unitIds)
        {
            var unit = Units.GetValueOrDefault(unitId) ?? new SunSpecUnit(unitId);
            var (isFound, missingMarkerCause) = await SunSpecDiscovery.DiscoverUnitAsync(unit, _missingUnitIds.Contains(unitId), context, _catalog, IsRegisterDumpEnabled, _logger, cancellationToken).ConfigureAwait(false);
            if (isFound)
            {
                units[unitId] = unit;
            }
            else if (missingMarkerCause is not null)
            {
                missingMarkerCauses[unitId] = missingMarkerCause;
            }
        }

        return (units, missingMarkerCauses);
    }

    /// <summary>
    /// Gets the folder of user block definitions: the sibling folder "Blocks" of the model definitions folder, or
    /// <c>null</c> without a model definitions folder.
    /// </summary>
    internal string? GetBlockDefinitionsDirectory()
    {
        var modelDirectory = GetModelDefinitionsDirectory();
        var parent = modelDirectory is null ? null : Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(modelDirectory));
        return parent is null ? null : Path.Combine(parent, "Blocks");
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
    /// Mirrors the source diagnostics into <see cref="IsConnected"/>, <see cref="Status"/>, <see cref="StatusMessage"/>
    /// and <see cref="LastUpdated"/>. Disconnected reads as <see cref="ServiceStatus.Error"/> once the source reported an
    /// error, which stays set while it reconnects.
    /// </summary>
    internal void UpdateStatus(ModbusClientDiagnostics diagnostics)
    {
        IsConnected = diagnostics.IsOperational == true;
        LastUpdated = diagnostics.Polling.LastPollTime ?? LastUpdated;

        if (IsConnected)
        {
            Status = ServiceStatus.Running;
            StatusMessage = Volatile.Read(ref _discoveryStatusMessage);
        }
        else if (diagnostics.LastError is { } lastError)
        {
            Status = ServiceStatus.Error;
            StatusMessage = SunSpecConnectionFailure.IsConnectionRefused(lastError) ? SunSpecConnectionFailure.ConnectionRefusedMessage : lastError.Message;
        }
        else
        {
            Status = ServiceStatus.Starting;
            StatusMessage = "Connecting...";
        }
    }

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        _startFailure = null;
        // Started here rather than from the run loop, which the base start only schedules: the source registers in its
        // own start, and inside this one that registration counts towards startup completion.
        if (!string.IsNullOrWhiteSpace(HostAddress) && TryPrepareSource(SourceRestart.ConfigurationChanged, out _))
        {
            _startFailure = await TryStartSourceAsync(cancellationToken).ConfigureAwait(false);
        }

        await base.StartAsync(cancellationToken).ConfigureAwait(false);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken).ConfigureAwait(false);

        // After the run loop has exited, and also for a loop that never ran because this stop landed first.
        await StopSourceAsync(isConnectionStateKept: false, cancellationToken).ConfigureAwait(false);

        IsConnected = false;
        Status = ServiceStatus.Stopped;
        StatusMessage = null;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var restart = SourceRestart.ConfigurationChanged;
        while (!stoppingToken.IsCancellationRequested)
        {
            var hostAddress = HostAddress;
            if (string.IsNullOrWhiteSpace(hostAddress))
            {
                // An edit can clear the address after the start read it, so the start's source may still run.
                Interlocked.Exchange(ref _startFailure, null);
                await StopSourceAsync(isConnectionStateKept: false, stoppingToken).ConfigureAwait(false);
                Status = ServiceStatus.Stopped;
                StatusMessage = "No host address configured";
                await WaitWithoutSourceAsync(Timeout.InfiniteTimeSpan, GetValueExpiry(GetEffectivePollingInterval(), MinimumValueExpiry), stoppingToken).ConfigureAwait(false);
                restart = SourceRestart.ConfigurationChanged;
                continue;
            }

            restart = await RunSourceAsync(hostAddress, restart, stoppingToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Runs the source, or starts one, until a configuration edit, a chain change, a rediscovery, a failure or missing
    /// data asks for a new one, then stops it so that the next one never polls beside it, and waits the reconnect delay.
    /// Returns without stopping it when the subject stops, whose own stop does.
    /// </summary>
    private async Task<SourceRestart> RunSourceAsync(string hostAddress, SourceRestart previousRestart, CancellationToken stoppingToken)
    {
        var isPlannedRediscovery = previousRestart == SourceRestart.Rediscovery;

        var failure = Interlocked.Exchange(ref _startFailure, null);
        if (failure is null && Volatile.Read(ref _source) is null)
        {
            if (!TryPrepareSource(previousRestart, out var configurationError))
            {
                _logger.LogError(configurationError, "SunSpec device {HostAddress} has an invalid configuration.", hostAddress);
                Status = ServiceStatus.Error;
                StatusMessage = configurationError.Message;
                await WaitWithoutSourceAsync(Timeout.InfiniteTimeSpan, GetValueExpiry(GetEffectivePollingInterval(), MinimumValueExpiry), stoppingToken).ConfigureAwait(false);
                return SourceRestart.ConfigurationChanged;
            }

            if (!isPlannedRediscovery)
            {
                Status = ServiceStatus.Starting;
                StatusMessage = "Connecting...";
            }

            failure = await TryStartSourceAsync(stoppingToken).ConfigureAwait(false);
        }

        var source = Volatile.Read(ref _source);
        var restart = await WatchSourceAsync(source, failure, hostAddress, isPlannedRediscovery, stoppingToken).ConfigureAwait(false);
        if (stoppingToken.IsCancellationRequested)
        {
            return restart;
        }

        // Awaited before the next source connects, which a device that accepts a single client needs.
        await StopSourceAsync(isConnectionStateKept: restart == SourceRestart.Rediscovery, stoppingToken).ConfigureAwait(false);
        return await WaitToReconnectAsync(source, restart, stoppingToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reports a source that failed to start, or mirrors a running one until it must restart, and returns why.
    /// </summary>
    private async Task<SourceRestart> WatchSourceAsync(
        ModbusSubjectClientSource? source, Exception? startFailure, string hostAddress, bool isPlannedRediscovery, CancellationToken stoppingToken)
    {
        if (startFailure is not null)
        {
            // A start that the stop canceled did not fail.
            if (!stoppingToken.IsCancellationRequested)
            {
                ReportFailure(startFailure, hostAddress);
            }

            return SourceRestart.Failed;
        }

        if (source is null)
        {
            return SourceRestart.ConfigurationChanged;
        }

        try
        {
            return await MonitorSourceAsync(source, hostAddress, isPlannedRediscovery, _valueExpiry, _sourceStartTimestamp, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopping: the subject's own stop stops the source.
            return SourceRestart.ConfigurationChanged;
        }
        catch (Exception exception)
        {
            ReportFailure(exception, hostAddress);
            return SourceRestart.Failed;
        }
    }

    /// <summary>
    /// Waits the reconnect delay after <paramref name="source"/> stopped, and returns why the next source starts.
    /// </summary>
    private async Task<SourceRestart> WaitToReconnectAsync(ModbusSubjectClientSource? source, SourceRestart restart, CancellationToken stoppingToken)
    {
        var valueExpiry = _valueExpiry;
        if (source is not null)
        {
            // A poll the source completed after the last status update.
            ObservePolledData(source.Diagnostics.Polling.LastPollTime);
        }

        var reconnectDelay = restart is SourceRestart.Unreachable or SourceRestart.NoData
            ? BackOff(SunSpecConnectionFailure.GetBackOffCause(restart, source?.Diagnostics.LastError, valueExpiry))
            : GetReconnectDelay(restart, _sourceConfiguration.PollingInterval, RediscoveryReconnectDelay);

        // A planned rediscovery reconnects within a moment and keeps the values, so it never clears them.
        var hasConfigurationChanged = restart == SourceRestart.Rediscovery
            ? await WaitForConfigurationChangeOnClockAsync(reconnectDelay, stoppingToken).ConfigureAwait(false)
            : await WaitWithoutSourceAsync(reconnectDelay, valueExpiry, stoppingToken).ConfigureAwait(false);

        return hasConfigurationChanged ? SourceRestart.ConfigurationChanged : restart;
    }

    private void ReportFailure(Exception exception, string hostAddress)
    {
        _logger.LogError(exception, "SunSpec device {HostAddress} failed.", hostAddress);
        Status = ServiceStatus.Error;
        StatusMessage = exception.Message;
    }

    /// <summary>Creates and starts a source, and returns why it failed, having stopped and disposed it, or null.</summary>
    private async Task<Exception?> TryStartSourceAsync(CancellationToken cancellationToken)
    {
        try
        {
            var source = this.CreateModbusClientSource(_sourceConfiguration, _logger);
            source.Diagnostics.Changed += RequestStatusCheck;
            source.PollCompleted += RequestStatusCheck;
            _hasPollTimeAtInitialLoad = false;
            Volatile.Write(ref _source, source);
            _sourceStartTimestamp = Clock.GetTimestamp();
            await source.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            await StopSourceAsync(isConnectionStateKept: false, CancellationToken.None).ConfigureAwait(false);
            return exception;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            // Published after a stop that already took the previous source, which only a timed out stop leaves running.
            await StopSourceAsync(isConnectionStateKept: false, CancellationToken.None).ConfigureAwait(false);
        }

        return null;
    }

    /// <summary>
    /// Stops and disposes the source, if this caller takes it. A canceled token cuts the source's own stop short; the
    /// dispose still runs.
    /// </summary>
    private async Task StopSourceAsync(bool isConnectionStateKept, CancellationToken cancellationToken)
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
            _logger.LogWarning(exception, "Failed to stop the Modbus source of {Device}.", Title);
        }

        try
        {
            await source.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Failed to dispose the Modbus source of {Device}.", Title);
        }

        if (!isConnectionStateKept)
        {
            IsConnected = false;
        }
    }

    /// <summary>
    /// Mirrors the source diagnostics into this device's state, which are not tracked properties, until the source must
    /// restart or the configuration changes.
    /// </summary>
    private async Task<SourceRestart> MonitorSourceAsync(
        ModbusSubjectClientSource source, string hostAddress, bool isPlannedRediscovery, TimeSpan valueExpiry, long sourceStartTimestamp,
        CancellationToken stoppingToken)
    {
        // A planned rediscovery keeps the previous connection's state until this one is up or fails, so the device does
        // not appear to restart.
        var isKeepingStatus = isPlannedRediscovery;
        using var deadlineTimer = Clock.CreateTimer(
            static state => ((SunSpecDevice)state!).RequestStatusCheck(), this, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        while (!stoppingToken.IsCancellationRequested)
        {
            var diagnostics = source.Diagnostics;
            var isOperational = diagnostics.IsOperational == true;
            isKeepingStatus &= !isOperational && diagnostics.LastError is null;
            if (!isKeepingStatus)
            {
                UpdateStatus(diagnostics);
            }

            ObservePolledData(diagnostics.Polling.LastPollTime);
            ResetReconnectBackOffOncePolled(diagnostics);

            // Before the checks below, so a deadline that passes meanwhile is either seen by them or wakes this loop.
            deadlineTimer.Change(GetTimeUntilNextDeadline(sourceStartTimestamp, valueExpiry, isOperational), Timeout.InfiniteTimeSpan);
            if (HasSourceFailed(diagnostics))
            {
                return SourceRestart.Unreachable;
            }

            // Values are only cleared while no source exists, so a source that cannot deliver ends: one that keeps
            // retrying an invalid mapping, or a connected one whose requests all fail, such as a gateway whose device is offline.
            if (GetTimeUntilNoDataRestart(sourceStartTimestamp, valueExpiry) <= TimeSpan.Zero)
            {
                _logger.LogDebug("SunSpec device {HostAddress} delivered no data for {Seconds} seconds; ending the connection to clear its values.", hostAddress, valueExpiry.TotalSeconds);
                return SourceRestart.NoData;
            }

            if (HasChainChanged(hostAddress))
            {
                return SourceRestart.ChainChanged;
            }

            if (GetTimeUntilRediscovery(isOperational) <= TimeSpan.Zero)
            {
                _logger.LogDebug("SunSpec device {HostAddress} misses configured units or has blocks still to probe; discovering again.", hostAddress);
                return SourceRestart.Rediscovery;
            }

            if (await WaitForConfigurationChangeAsync(TimeSpan.Zero, stoppingToken).ConfigureAwait(false))
            {
                break;
            }

            await _statusCheckRequested.WaitAsync(stoppingToken).ConfigureAwait(false);
        }

        return SourceRestart.ConfigurationChanged;
    }

    /// <summary>
    /// Gets how long to wait before the next connect: one polling interval after an exception of the run loop or a chain
    /// change, which may come from a device still rebuilding its chain, a short moment after a planned rediscovery, and
    /// none after a configuration change. <see cref="SourceRestart.Unreachable"/> and <see cref="SourceRestart.NoData"/>
    /// wait <see cref="GetNextReconnectBackOffDelay"/> instead.
    /// </summary>
    internal static TimeSpan GetReconnectDelay(SourceRestart restart, TimeSpan pollingInterval, TimeSpan rediscoveryReconnectDelay) => restart switch
    {
        SourceRestart.Failed or SourceRestart.ChainChanged => pollingInterval,
        SourceRestart.Rediscovery => rediscoveryReconnectDelay,
        _ => TimeSpan.Zero
    };

    /// <summary>
    /// Gets the interval until the next rediscovery after a discovery: <paramref name="initial"/> when the found units
    /// changed, twice <paramref name="current"/> (at most an hour) after a planned rediscovery that found the same
    /// units, and <paramref name="current"/> otherwise.
    /// </summary>
    internal static TimeSpan GetNextRediscoveryInterval(TimeSpan current, TimeSpan initial, bool isPlannedRediscovery, bool haveFoundUnitsChanged)
    {
        if (haveFoundUnitsChanged)
        {
            return initial;
        }

        if (!isPlannedRediscovery)
        {
            return current;
        }

        var doubled = current * 2;
        return doubled < MaximumRediscoveryInterval ? doubled : MaximumRediscoveryInterval;
    }

    /// <summary>
    /// Gets the next reconnect back-off delay: <paramref name="minimumDelay"/> first, then twice the previous delay, at
    /// most <see cref="MaximumReconnectBackOffDelay"/>.
    /// </summary>
    internal static TimeSpan GetNextReconnectBackOffDelay(TimeSpan previous, TimeSpan minimumDelay)
    {
        var next = previous > TimeSpan.Zero ? previous * 2 : minimumDelay;
        return next < MaximumReconnectBackOffDelay ? next : MaximumReconnectBackOffDelay;
    }

    /// <summary>
    /// Gets the time until a source delivered no data for <paramref name="valueExpiry"/>, zero or less once it did. Measured
    /// from the later of the last data and the source's start, so a source never ends for the time before it started.
    /// </summary>
    internal static TimeSpan GetTimeUntilNoData(TimeSpan sinceLastData, TimeSpan sinceSourceStart, TimeSpan valueExpiry)
        => valueExpiry - (sinceLastData < sinceSourceStart ? sinceLastData : sinceSourceStart);

    /// <summary>
    /// Gets how long the device may deliver no data before its values are cleared: three polling intervals, at least
    /// <paramref name="minimum"/>.
    /// </summary>
    internal static TimeSpan GetValueExpiry(TimeSpan pollingInterval, TimeSpan minimum)
    {
        var expiry = pollingInterval * 3;
        return expiry > minimum ? expiry : minimum;
    }

    /// <summary>
    /// Gets after how many poll cycles in a row without a current value the connector sets a value to <c>null</c>
    /// (<see cref="ModbusClientConfiguration.MaximumUnreadCycles"/>): <paramref name="valueExpiry"/> in polling
    /// intervals, rounded up, at least 3.
    /// </summary>
    internal static int GetMaximumUnreadCycles(TimeSpan pollingInterval, TimeSpan valueExpiry)
    {
        var cycles = (valueExpiry.Ticks + pollingInterval.Ticks - 1) / pollingInterval.Ticks;
        return (int)Math.Max(cycles, 3);
    }

    // A configuration change starts the rediscovery back-off over and reports missing units and chains again.
    private void ResetDiscoveryState(TimeSpan pollingInterval)
    {
        _initialRediscoveryInterval = pollingInterval > MinimumRediscoveryInterval ? pollingInterval : MinimumRediscoveryInterval;
        Volatile.Write(ref _rediscoveryIntervalTicks, _initialRediscoveryInterval.Ticks);
        Volatile.Write(ref _reconnectBackOffDelayTicks, 0);
        _missingUnitIds = [];
        foreach (var unit in Units.Values)
        {
            unit.ChainDescription = null;
        }
    }

    /// <summary>
    /// Gets how long the status loop may wait for a signal: until the source delivered no data for too long or the next
    /// rediscovery is due, whichever is earlier, or forever when neither applies.
    /// </summary>
    private TimeSpan GetTimeUntilNextDeadline(long sourceStartTimestamp, TimeSpan valueExpiry, bool isOperational)
    {
        var untilNoData = GetTimeUntilNoDataRestart(sourceStartTimestamp, valueExpiry);
        var untilRediscovery = GetTimeUntilRediscovery(isOperational);
        var next = untilNoData is null || untilRediscovery < untilNoData ? untilRediscovery : untilNoData;

        // Rounded up, because a timer drops fractions of a millisecond and would wake the loop before the deadline.
        return next is { } remaining
            ? TimeSpan.FromMilliseconds(Math.Max(0, Math.Ceiling(remaining.TotalMilliseconds)))
            : Timeout.InfiniteTimeSpan;
    }

    // Null unless a configured unit is missing or a block is still pending while connected; zero or less once the
    // rediscovery interval passed since the last discovery.
    private TimeSpan? GetTimeUntilRediscovery(bool isOperational)
        => isOperational && Volatile.Read(ref _hasMissingParts)
            ? TimeSpan.FromTicks(Volatile.Read(ref _rediscoveryIntervalTicks)) - Clock.GetElapsedTime(Volatile.Read(ref _lastDiscoveryTimestamp))
            : null;

    /// <summary>
    /// Validates the configuration and prepares the discovery for the next source, so that a configuration only an edit
    /// can fix is reported as such rather than as a failure that is retried.
    /// </summary>
    private bool TryPrepareSource(SourceRestart restart, [NotNullWhen(false)] out Exception? error)
    {
        var pollingInterval = GetEffectivePollingInterval();
        var valueExpiry = GetValueExpiry(pollingInterval, MinimumValueExpiry);
        if (restart == SourceRestart.ConfigurationChanged)
        {
            ResetDiscoveryState(pollingInterval);
        }

        if (!TryGetUnitIds(UnitIds, out var unitIds, out var unitIdError))
        {
            error = new ArgumentException(unitIdError);
            return false;
        }

        SunSpecModelCatalog catalog;
        IReadOnlyDictionary<string, SunSpecBlockDefinition> blockDefinitions;
        string? definitionError;
        ModbusClientConfiguration configuration;
        try
        {
            catalog = new SunSpecModelCatalog(_definitionDirectory.Load(GetModelDefinitionsDirectory(), SunSpecModelFactory.IsGenerated, _logger));
            blockDefinitions = _blockDefinitionDirectory.Load(GetBlockDefinitionsDirectory(), _logger, out definitionError);
            configuration = new ModbusClientConfiguration
            {
                Host = HostAddress ?? string.Empty,
                Port = Port,
                UnitId = unitIds[0],
                PollingInterval = pollingInterval,
                ConnectRequestDelay = GetEffectiveConnectRequestDelay(),
                RequestTimeout = RequestTimeout,
                MaximumRegisterGap = MaximumRegisterGap,
                MaximumUnreadCycles = GetMaximumUnreadCycles(pollingInterval, valueExpiry)
            };
            configuration.Validate();
        }
        catch (Exception exception)
        {
            error = exception;
            return false;
        }

        // A skipped file may be meant to replace a built-in layout that stalls the device, so no block is read with the
        // built-in in its place.
        if (definitionError is not null && Blocks is { Length: > 0 })
        {
            error = new InvalidDataException(definitionError);
            return false;
        }

        if (!SunSpecBlockConfigurationValidator.TryValidate(Blocks, unitIds, blockDefinitions, out var blocks, out var blockError))
        {
            error = new InvalidDataException(blockError);
            return false;
        }

        // Not reset with the other discovery state: changing an unrelated setting must not probe a block that may stall
        // the device again.
        if (_blockStatesEndpoint != (HostAddress, Port))
        {
            _blockStatesEndpoint = (HostAddress, Port);
            _blockStates = [];
        }

        _blockStates = SunSpecBlockDiscovery.KeepUnchangedStates(_blockStates, BlockConfigurations, BlockDefinitions, blocks, blockDefinitions);
        BlockDefinitions = blockDefinitions;
        BlockConfigurations = blocks;

        _unitIds = unitIds;
        _catalog = catalog;
        _sourceConfiguration = configuration;
        _valueExpiry = valueExpiry;
        _isPlannedRediscovery = restart == SourceRestart.Rediscovery;

        // The models still hold the previous source's polls, so they are only compared again after this source's discovery.
        Volatile.Write(ref _isChainGuardArmed, false);
        error = null;
        return true;
    }

    /// <summary>
    /// Gets whether a polled model ID differs from the model discovered at that address, which means the chain changed
    /// without a reconnect.
    /// </summary>
    private bool HasChainChanged(string hostAddress)
    {
        if (!Volatile.Read(ref _isChainGuardArmed))
        {
            return false;
        }

        foreach (var unit in Units.Values)
        {
            foreach (var model in unit.Devices.SelectMany(device => device.GetModels()))
            {
                // A device that is starting may answer with zeros for a moment, which is no chain change.
                if (model.ModelIdRegister is { } polledModelId && polledModelId != 0 && polledModelId != model.ModelId)
                {
                    _logger.LogWarning(
                        "SunSpec device {HostAddress} unit {UnitId} reports model {PolledModelId} at {Address} instead of {ModelId}; discovering its model chain again.",
                        hostAddress, unit.UnitId, polledModelId, model.BaseAddress, model.ModelId);
                    return true;
                }
            }
        }

        return false;
    }

    private static string? JoinMessages(params string?[] messages)
    {
        var parts = messages.Where(message => !string.IsNullOrEmpty(message)).ToArray();
        return parts.Length == 0 ? null : string.Join("; ", parts);
    }

    // A completed discovery or initial load alone does not reset the delay, because a device may answer them and fail
    // every poll. TotalPolls counts the initial load once it completed and is read before the poll time, which the
    // poller writes before counting the cycle, so a poll time that differs from the one read then is data of a later poll.
    private void ResetReconnectBackOffOncePolled(ModbusClientDiagnostics diagnostics)
    {
        if (!_hasPollTimeAtInitialLoad)
        {
            if (diagnostics.Polling.TotalPolls > 0)
            {
                _pollTimeAtInitialLoad = diagnostics.Polling.LastPollTime;
                _hasPollTimeAtInitialLoad = true;
            }
        }
        else if (diagnostics.Polling.LastPollTime != _pollTimeAtInitialLoad)
        {
            Volatile.Write(ref _reconnectBackOffDelayTicks, 0);
        }
    }

    // A new source starts without an error, so every error it reports is a new failure. An invalid mapping is a
    // configuration error, shown as such and fixed only by a configuration change, so it does not count as a connection
    // failure. A rejected poll request is a per-cycle failure and no error.
    private static bool HasSourceFailed(ModbusClientDiagnostics diagnostics)
        => diagnostics.LastError is not (null or ModbusConfigurationException);

    /// <summary>
    /// Waits like <see cref="WaitForConfigurationChangeAsync"/> while no source exists, and clears the values once
    /// <paramref name="valueExpiry"/> passed since the last data, also when that falls inside the wait.
    /// </summary>
    private async Task<bool> WaitWithoutSourceAsync(TimeSpan timeout, TimeSpan valueExpiry, CancellationToken cancellationToken)
    {
        var isInfinite = timeout == Timeout.InfiniteTimeSpan;
        var startTimestamp = Clock.GetTimestamp();
        while (!cancellationToken.IsCancellationRequested)
        {
            ClearExpiredValues(valueExpiry);

            var remaining = isInfinite ? timeout : timeout - Clock.GetElapsedTime(startTimestamp);
            if (!isInfinite && remaining <= TimeSpan.Zero)
            {
                return false;
            }

            var untilExpiry = GetTimeUntilValueExpiry(valueExpiry);
            var isWaitingForExpiry = untilExpiry is { } value && (isInfinite || value < remaining);
            if (await WaitForConfigurationChangeOnClockAsync(isWaitingForExpiry ? untilExpiry.GetValueOrDefault() : remaining, cancellationToken).ConfigureAwait(false))
            {
                return true;
            }

            if (!isWaitingForExpiry)
            {
                return false;
            }
        }

        return false;
    }

    // Null while no value is left to clear; never negative, because a wait of exactly minus one millisecond never ends.
    private TimeSpan? GetTimeUntilValueExpiry(TimeSpan valueExpiry)
        => Volatile.Read(ref _hasUnclearedValues)
            ? TimeSpan.FromTicks(Math.Max(0, (valueExpiry - Clock.GetElapsedTime(_lastDataTimestamp)).Ticks))
            : null;

    /// <summary>
    /// Records a poll time that differs from the last one seen as new data, which marks the values as not cleared while
    /// a unit exists. Each source has its own diagnostics, so a poll time from another source is new data too.
    /// </summary>
    internal void ObservePolledData(DateTimeOffset? lastPollTime)
    {
        if (lastPollTime is null || lastPollTime == _lastPollTime)
        {
            return;
        }

        _lastPollTime = lastPollTime;
        _lastDataTimestamp = Clock.GetTimestamp();
        lock (_unclearedValuesLock)
        {
            if (Units.Count > 0)
            {
                Volatile.Write(ref _hasUnclearedValues, true);
            }
        }
    }

    private bool HaveValuesExpired(TimeSpan valueExpiry)
        => Volatile.Read(ref _hasUnclearedValues) && Clock.GetElapsedTime(_lastDataTimestamp) >= valueExpiry;

    // Null while no value is left to clear.
    private TimeSpan? GetTimeUntilNoDataRestart(long sourceStartTimestamp, TimeSpan valueExpiry)
        => Volatile.Read(ref _hasUnclearedValues)
            ? GetTimeUntilNoData(Clock.GetElapsedTime(_lastDataTimestamp), Clock.GetElapsedTime(sourceStartTimestamp), valueExpiry + NoDataMargin)
            : null;

    /// <summary>
    /// Sets the next growing reconnect delay and an error status naming <paramref name="cause"/> and the next attempt.
    /// </summary>
    private TimeSpan BackOff(string cause)
    {
        var delay = GetNextReconnectBackOffDelay(ReconnectBackOffDelay, MinimumReconnectBackOffDelay);
        Volatile.Write(ref _reconnectBackOffDelayTicks, delay.Ticks);
        Status = ServiceStatus.Error;
        StatusMessage = JoinMessages($"{cause}; next attempt in {delay.TotalSeconds:0} seconds", Volatile.Read(ref _discoveryStatusMessage));
        return delay;
    }

    // Only called while no source exists: a source applies its fresh bindings once it is operational, and a clear after
    // that apply would leave unchanged values null until their registers change.
    private void ClearExpiredValues(TimeSpan valueExpiry)
    {
        if (!HaveValuesExpired(valueExpiry))
        {
            return;
        }

        // Reset also when clearing fails, so the wait does not retry it without pause.
        Volatile.Write(ref _hasUnclearedValues, false);
        try
        {
            SunSpecValueClearing.ClearValues(Units.Values, this);
            _logger.LogWarning("SunSpec device {HostAddress} delivered no data for {Seconds} seconds; its values are cleared until it answers again.", GetLoggedHostAddress(), valueExpiry.TotalSeconds);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Failed to clear the values of SunSpec device {HostAddress}.", GetLoggedHostAddress());
        }
    }

    // Values are also cleared while no host address is configured.
    private string GetLoggedHostAddress()
    {
        var hostAddress = HostAddress;
        return string.IsNullOrWhiteSpace(hostAddress) ? $"{Title} (no host)" : hostAddress;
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

    // Like WaitForConfigurationChangeAsync, but the timeout runs on Clock, so a test can advance it.
    private async Task<bool> WaitForConfigurationChangeOnClockAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (ReferenceEquals(Clock, TimeProvider.System) || timeout == Timeout.InfiniteTimeSpan || timeout <= TimeSpan.Zero)
        {
            return await WaitForConfigurationChangeAsync(timeout == Timeout.InfiniteTimeSpan ? timeout : TimeSpan.FromTicks(Math.Max(0, timeout.Ticks)), cancellationToken).ConfigureAwait(false);
        }

        using var timeoutSource = new CancellationTokenSource(timeout, Clock);
        using var linkedSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);
        try
        {
            await _configurationChanged.WaitAsync(linkedSource.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (timeoutSource.IsCancellationRequested || cancellationToken.IsCancellationRequested)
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
