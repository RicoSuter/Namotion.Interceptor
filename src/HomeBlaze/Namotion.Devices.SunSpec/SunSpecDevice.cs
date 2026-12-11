using System.ComponentModel;
using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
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
using Namotion.Interceptor.Modbus.Client;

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

    // Bridges the ID and length registers between models and pad registers; a SunSpec map is contiguous.
    internal const int MaximumRegisterGap = 2;

    private const string ConnectionRefusedMessage = "Connection refused: the device may accept only one Modbus TCP client";

    private const string CannotBeReachedMessage = "The device cannot be reached";

    // Decoupled from the polling interval so a (re)connect or a lost connection shows within a second.
    private static readonly TimeSpan StatusRefreshInterval = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan MaximumRediscoveryInterval = TimeSpan.FromHours(1);


    private readonly ILogger<SunSpecDevice> _logger;
    private readonly SemaphoreSlim _configurationChanged = new(0, 1);
    private readonly SunSpecDefinitionDirectory _definitionDirectory = new();
    private readonly SunSpecBlockDefinitionDirectory _blockDefinitionDirectory = new();

    // Set before a source starts; read by its discovery on the source's thread.
    private byte[] _unitIds = [];
    private SunSpecModelCatalog _catalog = SunSpecModelCatalog.Empty;
    private TimeSpan _initialRediscoveryInterval;
    private bool _isPlannedRediscovery;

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

    // The poll time the current source reported once its initial load completed, and whether it was read yet; run loop only.
    private DateTimeOffset? _pollTimeAtInitialLoad;
    private bool _hasPollTimeAtInitialLoad;

    // Set by a discovery, cleared by a configuration change, read by the run loop when a source starts.
    private bool _hasDiscoveredSinceConfigurationChange;

    // The source's last error when its first discovery started, boxed because that error may be null; null until then.
    // Set by the run loop when a source starts, by that source's first discovery while still null, read by the status loop.
    private StrongBox<Exception?>? _errorAtFirstDiscovery;
    private bool _hasSource;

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

        // A connection failure after a discovery: reconnect after a growing delay.
        Unreachable,

        // No data for the value expiry since the later of the source's start and the last data: reconnect after a
        // growing delay, like Unreachable.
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
    /// Gets or sets the shortest first reconnect back-off delay, the retry time of the Modbus source
    /// (<see cref="ModbusClientConfiguration.RetryTime"/>, 10 seconds). Only tests lower it.
    /// </summary>
    internal TimeSpan MinimumReconnectBackOffDelay { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Gets the last reconnect back-off delay, after a connection failure that followed a discovery or a source that
    /// delivered no data; zero until then, and again once a source read data after its initial load or the configuration
    /// changed.
    /// </summary>
    internal TimeSpan ReconnectBackOffDelay => TimeSpan.FromTicks(Volatile.Read(ref _reconnectBackOffDelayTicks));

    /// <summary>
    /// Gets or sets the delay before reconnecting after a planned rediscovery, which gives a device that accepts a single
    /// client time to release the previous connection. Only tests change it.
    /// </summary>
    internal TimeSpan RediscoveryReconnectDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Gets or sets the clock of the device's deadlines: the value expiry, the reconnect delays and the rediscovery
    /// interval. The status refresh and the Modbus source run in real time. Only tests replace it.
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
    /// Gets whether a Modbus source exists: from its start until it is released, before the reconnect delay.
    /// </summary>
    internal bool HasSource => Volatile.Read(ref _hasSource);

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
        RecordErrorAtFirstDiscovery(context);
        Volatile.Write(ref _hasDiscoveredSinceConfigurationChange, true);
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
        try
        {
            _configurationChanged.Release();
        }
        catch (SemaphoreFullException)
        {
            // A change is already signaled and not yet consumed, which covers this one.
        }
        catch (ObjectDisposedException)
        {
            // The device is disposed, so there is no source left to restart.
        }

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
            StatusMessage = IsConnectionRefused(lastError) ? ConnectionRefusedMessage : lastError.Message;
        }
        else
        {
            Status = ServiceStatus.Starting;
            StatusMessage = "Connecting...";
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var restart = SourceRestart.ConfigurationChanged;
        while (!stoppingToken.IsCancellationRequested)
        {
            var hostAddress = HostAddress;
            if (string.IsNullOrWhiteSpace(hostAddress))
            {
                Status = ServiceStatus.Stopped;
                StatusMessage = "No host address configured";
                await WaitWithoutSourceAsync(Timeout.InfiniteTimeSpan, GetValueExpiry(GetEffectivePollingInterval(), MinimumValueExpiry), stoppingToken).ConfigureAwait(false);
                restart = SourceRestart.ConfigurationChanged;
                continue;
            }

            restart = await RunSourceAsync(hostAddress, restart, stoppingToken).ConfigureAwait(false);
        }

        IsConnected = false;
        Status = ServiceStatus.Stopped;
        StatusMessage = null;
    }

    private async Task<SourceRestart> RunSourceAsync(string hostAddress, SourceRestart previousRestart, CancellationToken stoppingToken)
    {
        // Captured once, so a configuration edit applies only through the restart it signals.
        var pollingInterval = GetEffectivePollingInterval();
        var valueExpiry = GetValueExpiry(pollingInterval, MinimumValueExpiry);
        if (previousRestart == SourceRestart.ConfigurationChanged)
        {
            ResetDiscoveryState(pollingInterval);
        }

        var isPlannedRediscovery = previousRestart == SourceRestart.Rediscovery;
        _isPlannedRediscovery = isPlannedRediscovery;
        var source = await TryCreateSourceAsync(hostAddress, pollingInterval, valueExpiry, stoppingToken).ConfigureAwait(false);
        if (source is null)
        {
            return SourceRestart.ConfigurationChanged;
        }

        var restart = SourceRestart.ConfigurationChanged;
        try
        {
            if (!isPlannedRediscovery)
            {
                Status = ServiceStatus.Starting;
                StatusMessage = "Connecting...";
            }

            // See HasFailedAfterDiscovery; a source after a planned rediscovery starts with the grace instead.
            Volatile.Write(
                ref _errorAtFirstDiscovery,
                Volatile.Read(ref _hasDiscoveredSinceConfigurationChange) && !isPlannedRediscovery ? new StrongBox<Exception?>(null) : null);
            Volatile.Write(ref _hasSource, true);
            _hasPollTimeAtInitialLoad = false;
            var sourceStartTimestamp = Clock.GetTimestamp();
            await this.AttachHostedServiceAsync(source, stoppingToken).ConfigureAwait(false);
            restart = await MonitorSourceAsync(source, hostAddress, isPlannedRediscovery, valueExpiry, sourceStartTimestamp, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopping: the source is released below.
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "SunSpec device {HostAddress} failed.", hostAddress);
            Status = ServiceStatus.Error;
            StatusMessage = exception.Message;
            restart = SourceRestart.Failed;
        }
        finally
        {
            await ReleaseSourceAsync(source, hostAddress, isConnectionStateKept: restart == SourceRestart.Rediscovery, stoppingToken).ConfigureAwait(false);
            Volatile.Write(ref _hasSource, false);
        }

        // A poll the source completed after the last status update.
        ObservePolledData(source.Diagnostics.Polling.LastPollTime);

        var reconnectDelay = restart is SourceRestart.Unreachable or SourceRestart.NoData
            ? BackOff(GetBackOffCause(restart, source.Diagnostics.LastError, valueExpiry), pollingInterval)
            : GetReconnectDelay(restart, pollingInterval, RediscoveryReconnectDelay);

        // A planned rediscovery reconnects within a moment and keeps the values, so it never clears them.
        var hasConfigurationChanged = restart == SourceRestart.Rediscovery
            ? await WaitForConfigurationChangeOnClockAsync(reconnectDelay, stoppingToken).ConfigureAwait(false)
            : await WaitWithoutSourceAsync(reconnectDelay, valueExpiry, stoppingToken).ConfigureAwait(false);

        return hasConfigurationChanged ? SourceRestart.ConfigurationChanged : restart;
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
            ArmFailureCountingAfterRediscoveryGrace(isPlannedRediscovery, sourceStartTimestamp, diagnostics);
            if (HasFailedAfterDiscovery(diagnostics))
            {
                return SourceRestart.Unreachable;
            }

            // Values are only cleared while no source exists, so a source that cannot deliver ends: one that keeps
            // retrying its connect, or a connected one whose requests all fail, such as a gateway whose device is offline.
            if (HasSourceDeliveredNoData(sourceStartTimestamp, valueExpiry))
            {
                _logger.LogDebug("SunSpec device {HostAddress} delivered no data for {Seconds} seconds; ending the connection to clear its values.", hostAddress, valueExpiry.TotalSeconds);
                return SourceRestart.NoData;
            }

            if (HasChainChanged(hostAddress))
            {
                return SourceRestart.ChainChanged;
            }

            if (IsRediscoveryDue(hostAddress, isOperational))
            {
                return SourceRestart.Rediscovery;
            }

            if (await WaitForConfigurationChangeAsync(StatusRefreshInterval, stoppingToken).ConfigureAwait(false))
            {
                break;
            }
        }

        return SourceRestart.ConfigurationChanged;
    }

    /// <summary>
    /// Gets how long to wait before the next connect: one polling interval after a failure or a chain change, which
    /// may come from a device still rebuilding its chain, a short moment after a planned rediscovery, and none after a
    /// configuration change. <see cref="SourceRestart.Unreachable"/> and <see cref="SourceRestart.NoData"/> wait
    /// <see cref="GetNextReconnectBackOffDelay"/> instead.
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
    /// Gets the next reconnect back-off delay: the longer of <paramref name="pollingInterval"/> and
    /// <paramref name="minimumDelay"/> first, then twice the previous delay, at most <see cref="MaximumReconnectBackOffDelay"/>.
    /// </summary>
    internal static TimeSpan GetNextReconnectBackOffDelay(TimeSpan previous, TimeSpan pollingInterval, TimeSpan minimumDelay)
    {
        var first = pollingInterval > minimumDelay ? pollingInterval : minimumDelay;
        var next = previous > TimeSpan.Zero ? previous * 2 : first;
        return next < MaximumReconnectBackOffDelay ? next : MaximumReconnectBackOffDelay;
    }

    /// <summary>
    /// Gets whether a source delivered no data for <paramref name="valueExpiry"/>, measured from the later of the last
    /// data and the source's start, so a source never ends for the time before it started.
    /// </summary>
    internal static bool HasDeliveredNoData(TimeSpan sinceLastData, TimeSpan sinceSourceStart, TimeSpan valueExpiry)
        => (sinceLastData < sinceSourceStart ? sinceLastData : sinceSourceStart) >= valueExpiry;

    /// <summary>
    /// Gets what the status names as the cause of a growing reconnect delay: no data for <paramref name="valueExpiry"/>
    /// after <see cref="SourceRestart.NoData"/>, otherwise <see cref="GetConnectionFailureCause"/>.
    /// </summary>
    internal static string GetBackOffCause(SourceRestart restart, Exception? lastError, TimeSpan valueExpiry)
        => restart == SourceRestart.NoData
            ? $"The device delivered no data for {valueExpiry.TotalSeconds:0} seconds"
            : GetConnectionFailureCause(lastError);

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
        Volatile.Write(ref _hasDiscoveredSinceConfigurationChange, false);
        _missingUnitIds = [];
        foreach (var unit in Units.Values)
        {
            unit.ChainDescription = null;
        }
    }

    /// <summary>
    /// Gets whether a configured unit is missing or a block is still pending while connected, and the rediscovery interval
    /// passed since the last discovery.
    /// </summary>
    private bool IsRediscoveryDue(string hostAddress, bool isOperational)
    {
        if (!isOperational || !Volatile.Read(ref _hasMissingParts) ||
            Clock.GetElapsedTime(Volatile.Read(ref _lastDiscoveryTimestamp)) < TimeSpan.FromTicks(Volatile.Read(ref _rediscoveryIntervalTicks)))
        {
            return false;
        }

        _logger.LogDebug("SunSpec device {HostAddress} misses configured units or has blocks still to probe; discovering again.", hostAddress);
        return true;
    }

    /// <summary>
    /// Prepares the discovery and creates the source, or reports an invalid configuration and waits for a change to it.
    /// </summary>
    private async Task<ModbusSubjectClientSource?> TryCreateSourceAsync(
        string hostAddress, TimeSpan pollingInterval, TimeSpan valueExpiry, CancellationToken stoppingToken)
    {
        if (TryGetUnitIds(UnitIds, out var unitIds, out var error))
        {
            try
            {
                _unitIds = unitIds;
                _catalog = new SunSpecModelCatalog(_definitionDirectory.Load(GetModelDefinitionsDirectory(), SunSpecModelFactory.IsGenerated, _logger));

                var blockDefinitions = _blockDefinitionDirectory.Load(GetBlockDefinitionsDirectory(), _logger, out var definitionError);

                // A skipped file may be meant to replace a built-in layout that stalls the device, so no block is read
                // with the built-in in its place.
                if (definitionError is not null && Blocks is { Length: > 0 })
                {
                    throw new InvalidDataException(definitionError);
                }

                if (!SunSpecBlockConfigurationValidator.TryValidate(Blocks, unitIds, blockDefinitions, out var blocks, out var blockError))
                {
                    throw new InvalidDataException(blockError);
                }

                // Not reset with the other discovery state: changing an unrelated setting must not probe a block that may
                // stall the device again.
                if (_blockStatesEndpoint != (HostAddress, Port))
                {
                    _blockStatesEndpoint = (HostAddress, Port);
                    _blockStates = [];
                }

                _blockStates = SunSpecBlockDiscovery.KeepUnchangedStates(_blockStates, BlockConfigurations, BlockDefinitions, blocks, blockDefinitions);
                BlockDefinitions = blockDefinitions;
                BlockConfigurations = blocks;

                // The models still hold the previous source's polls, so they are only compared again after this source's discovery.
                Volatile.Write(ref _isChainGuardArmed, false);

                return this.CreateModbusClientSource(
                    new ModbusClientConfiguration
                    {
                        Host = hostAddress,
                        Port = Port,
                        UnitId = unitIds[0],
                        PollingInterval = pollingInterval,
                        RequestTimeout = RequestTimeout,
                        MaximumRegisterGap = MaximumRegisterGap,
                        MaximumUnreadCycles = GetMaximumUnreadCycles(pollingInterval, valueExpiry)
                    },
                    _logger);
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "SunSpec device {HostAddress} has an invalid configuration.", hostAddress);
                error = exception.Message;
            }
        }

        Status = ServiceStatus.Error;
        StatusMessage = error;
        await WaitWithoutSourceAsync(Timeout.InfiniteTimeSpan, valueExpiry, stoppingToken).ConfigureAwait(false);
        return null;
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

    /// <summary>
    /// Gets whether <paramref name="exception"/> or one of its inner exceptions is a timeout, a reply that does not fit,
    /// or a socket or IO error such as a refused, reset or closed connection.
    /// </summary>
    internal static bool IsConnectionFailure(Exception exception)
        => HasInChain(exception, static current => current is TimeoutException or ModbusProtocolException or IOException or SocketException);

    /// <summary>
    /// Gets what the status names as the cause of a connection failure: a refused connection, a reply that does not fit,
    /// a device that stopped answering, a device that cannot be reached (no error, or a socket error other than a
    /// refused or closed connection, such as an unreachable host or an unresolved name), or otherwise a closed connection.
    /// </summary>
    internal static string GetConnectionFailureCause(Exception? exception)
    {
        if (exception is null)
        {
            return CannotBeReachedMessage;
        }

        if (IsConnectionRefused(exception))
        {
            return ConnectionRefusedMessage;
        }

        // The connection wraps a frame it cannot delimit in an IOException.
        if (HasInChain(exception, static current => current is ModbusProtocolException or InvalidDataException))
        {
            return "The device answered with a reply that does not fit";
        }

        if (HasInChain(exception, static current => current is TimeoutException))
        {
            return "The device stopped answering";
        }

        return HasInChain(exception, static current => current is SocketException socketException && !IsClosedConnection(socketException.SocketErrorCode))
            ? CannotBeReachedMessage
            : "The device closed the connection";
    }

    private static bool IsClosedConnection(SocketError error)
        => error switch
        {
            SocketError.ConnectionReset or SocketError.ConnectionAborted or SocketError.Shutdown => true,
            SocketError.Disconnecting or SocketError.NotConnected => true,
            _ => false
        };

    private static bool IsConnectionRefused(Exception exception)
        => HasInChain(exception, static current => current is SocketException { SocketErrorCode: SocketError.ConnectionRefused });

    private static bool HasInChain(Exception exception, Func<Exception, bool> predicate)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (predicate(current))
            {
                return true;
            }
        }

        return false;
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

    private void RecordErrorAtFirstDiscovery(ModbusDiscoveryContext context)
    {
        if (Volatile.Read(ref _errorAtFirstDiscovery) is null)
        {
            var lastError = (context.Source as ModbusSubjectClientSource)?.Diagnostics.LastError;
            Volatile.Write(ref _errorAtFirstDiscovery, new StrongBox<Exception?>(lastError));
        }
    }

    // A source after a planned rediscovery is exempt from the backoff until its own discovery, because a single-client
    // device may still hold the previous connection for a moment, but only for one retry time of the source: a device
    // that is gone by then escalates like after any other discovery.
    private void ArmFailureCountingAfterRediscoveryGrace(bool isPlannedRediscovery, long sourceStartTimestamp, ModbusClientDiagnostics diagnostics)
    {
        if (isPlannedRediscovery &&
            Volatile.Read(ref _errorAtFirstDiscovery) is null &&
            Volatile.Read(ref _hasDiscoveredSinceConfigurationChange) &&
            Clock.GetElapsedTime(sourceStartTimestamp) >= MinimumReconnectBackOffDelay)
        {
            Interlocked.CompareExchange(ref _errorAtFirstDiscovery, new StrongBox<Exception?>(diagnostics.LastError), null);
        }
    }

    // Before the device's first discovery since a configuration change, a failed connect keeps the normal retry: another
    // client may hold a single-client device's only connection. Afterwards every connection failure backs off, also a
    // refused connect of a later source before its own discovery and one of the source's own reconnects, so a device
    // that drops off after a backoff keeps escalating. The source keeps its last error until it stops, so an error that
    // was already there when its first discovery started is no new failure.
    private bool HasFailedAfterDiscovery(ModbusClientDiagnostics diagnostics)
        => Volatile.Read(ref _errorAtFirstDiscovery) is { } errorAtFirstDiscovery &&
           diagnostics.LastError is { } lastError &&
           !ReferenceEquals(lastError, errorAtFirstDiscovery.Value) &&
           IsConnectionFailure(lastError);

    private async Task ReleaseSourceAsync(ModbusSubjectClientSource source, string hostAddress, bool isConnectionStateKept, CancellationToken stoppingToken)
    {
        try
        {
            await this.DetachHostedServiceAsync(source, CancellationToken.None).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The hosting refuses detaching while the host stops, and then stops the source itself.
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Failed to detach the Modbus source of {HostAddress}.", hostAddress);
        }

        try
        {
            await source.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Failed to dispose the Modbus source of {HostAddress}.", hostAddress);
        }

        if (!isConnectionStateKept)
        {
            IsConnected = false;
        }
    }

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

    private bool HasSourceDeliveredNoData(long sourceStartTimestamp, TimeSpan valueExpiry)
        => Volatile.Read(ref _hasUnclearedValues) &&
           HasDeliveredNoData(Clock.GetElapsedTime(_lastDataTimestamp), Clock.GetElapsedTime(sourceStartTimestamp), valueExpiry);

    /// <summary>
    /// Sets the next growing reconnect delay and an error status naming <paramref name="cause"/> and the next attempt.
    /// </summary>
    private TimeSpan BackOff(string cause, TimeSpan pollingInterval)
    {
        var delay = GetNextReconnectBackOffDelay(ReconnectBackOffDelay, pollingInterval, MinimumReconnectBackOffDelay);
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
        catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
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
        catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    public override void Dispose()
    {
        base.Dispose();
        _configurationChanged.Dispose();
    }
}
