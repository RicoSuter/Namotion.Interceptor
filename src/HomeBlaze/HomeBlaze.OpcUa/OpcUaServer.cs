using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Hosting;
using Namotion.Interceptor.OpcUa;
using Namotion.Interceptor.OpcUa.Mapping;
using Namotion.Interceptor.OpcUa.Server;
using Namotion.Interceptor.Registry.Attributes;

namespace HomeBlaze.OpcUa;

/// <summary>
/// OPC UA server subject that exposes other subjects via OPC UA protocol.
/// </summary>
[Category("Integrations")]
[Description("Exposes subjects via OPC UA protocol")]
[DisplayName("OPC UA server")]
[SubjectIcon("Dns")]
[InterceptorSubject]
public partial class OpcUaServer : BackgroundService, IConfigurable, ITitleProvider, IIconProvider, IServerSubject
{
    private readonly RootManager _rootManager;
    private readonly SubjectPathResolver _pathResolver;
    private readonly ILogger<OpcUaServer> _logger;

    // Serializes creating and removing _serverService. Never held while waiting for startup: a stop must be
    // able to run meanwhile, also from a storage applying configuration under its own lock.
    private readonly SemaphoreSlim _serverLock = new(1, 1);

    // Canceled and replaced by every stop before it takes _serverLock, which ends the starts begun before it,
    // also one that finished waiting for startup. A replaced source is never disposed: a start may still be
    // linking to it.
    private CancellationTokenSource _startWaitCancellation = new();

    // Taken by UpdateDiagnostics and by the reset in DetachServerAsync, so a stopped server is never given diagnostics again.
    private readonly Lock _diagnosticsLock = new();

    // Wakes the loop of ExecuteAsync. Never disposed, because a connector may still signal it during the disposal.
    private readonly SemaphoreSlim _diagnosticsUpdateRequested = new(0, 1);

    private IOpcUaSubjectServer? _serverService;

    /// <summary>
    /// How long a start waits for startup to complete before it builds the address space anyway.
    /// </summary>
    internal static readonly TimeSpan StartupWaitTimeout = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Gets the clock of <see cref="StartupWaitTimeout"/>. Only tests replace it.
    /// </summary>
    internal TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    /// <summary>
    /// Gets how often the diagnostics without a change signal are read, such as the throughput rates. Only tests replace it.
    /// </summary>
    internal TimeSpan DiagnosticsSampleInterval { get; init; } = TimeSpan.FromSeconds(10);

    // Configuration properties (persisted to JSON)

    /// <summary>
    /// Display name of the server.
    /// </summary>
    [Configuration]
    public partial string Name { get; set; }

    /// <summary>
    /// Subject path to expose via OPC UA (e.g., "/" or "/Children[demo]").
    /// </summary>
    [Configuration]
    public partial string Path { get; set; }

    /// <summary>
    /// OPC UA application name. Uses default if not specified.
    /// </summary>
    [Configuration]
    public partial string? ApplicationName { get; set; }

    /// <summary>
    /// OPC UA namespace URI. Uses default if not specified.
    /// </summary>
    [Configuration]
    public partial string? NamespaceUri { get; set; }

    /// <summary>
    /// OPC UA root folder name. Uses default if not specified.
    /// </summary>
    [Configuration]
    public partial string? RootName { get; set; }

    /// <summary>
    /// OPC UA server base address (e.g., "opc.tcp://localhost:4840/"). Uses default if not specified.
    /// </summary>
    [Configuration]
    public partial string? BaseAddress { get; set; }

    /// <summary>
    /// Whether to clean the certificate store on start. Uses default if not specified.
    /// </summary>
    [Configuration]
    public partial bool? CleanCertificateStore { get; set; }

    /// <summary>
    /// Change buffer time in milliseconds. Uses default if not specified.
    /// </summary>
    [Configuration]
    public partial int? BufferTimeMs { get; set; }

    /// <summary>
    /// Whether the server is enabled and should auto-start on application startup.
    /// When stopped manually, this is set to false to prevent auto-restart.
    /// </summary>
    [Configuration]
    [State(Position = 0)]
    public partial bool IsEnabled { get; set; }

    // State properties (runtime only)

    /// <summary>
    /// Current server status.
    /// </summary>
    [State]
    public partial ServiceStatus Status { get; set; }

    /// <summary>
    /// Error message when Status is Error, or the last start error while the server is running but not accepting connections.
    /// </summary>
    [State]
    public partial string? StatusMessage { get; set; }

    /// <summary>
    /// Whether the server has started and accepts client connections. Null when not running or before the
    /// server has reported its liveness.
    /// </summary>
    [State]
    public partial bool? IsAcceptingConnections { get; set; }

    /// <summary>
    /// Average incoming changes per second (client writes to server). Null when not running.
    /// </summary>
    [State]
    [Category("Statistics")]
    public partial double? IncomingChangesPerSecond { get; set; }

    /// <summary>
    /// Average outgoing changes per second (subject changes pushed to OPC UA nodes). Null when not running.
    /// </summary>
    [State]
    [Category("Statistics")]
    public partial double? OutgoingChangesPerSecond { get; set; }

    /// <summary>
    /// Number of active OPC UA client sessions. Null when not running.
    /// </summary>
    [State]
    [Category("Statistics")]
    public partial int? ActiveSessionCount { get; set; }

    // Operations

    /// <summary>
    /// Starts the OPC UA server and enables auto-start on next application startup.
    /// </summary>
    [Operation(Title = "Start", Position = 1, Icon = "Start", RequiresConfirmation = true)]
    public Task StartAsync()
    {
        IsEnabled = true;
        return StartServerAsync(CancellationToken.None);
    }

    [Derived]
    [PropertyAttribute("Start", KnownAttributes.IsEnabled)]
    public bool Start_IsEnabled => Status == ServiceStatus.Stopped || Status == ServiceStatus.Error;

    /// <summary>
    /// Stops the OPC UA server and disables auto-start on next application startup.
    /// </summary>
    [Operation(Title = "Stop", Position = 2, Icon = "Stop", RequiresConfirmation = true)]
    public Task StopAsync()
    {
        IsEnabled = false;
        return StopServerAsync(CancellationToken.None);
    }

    [Derived]
    [PropertyAttribute("Stop", KnownAttributes.IsEnabled)]
    public bool Stop_IsEnabled => Status is ServiceStatus.Running or ServiceStatus.Starting; // TODO: Should check state of _serverService

    // Interface implementations

    /// <summary>
    /// Whether the server is running and accepts client connections.
    /// </summary>
    [Derived]
    public bool IsServerRunning => Status == ServiceStatus.Running && IsAcceptingConnections == true;

    public string? Title => Name;

    public string? IconName => "Dns";

    [Derived]
    public string? IconColor => IsServerRunning ? "Success" : null;

    public OpcUaServer(
        RootManager rootManager,
        SubjectPathResolver pathResolver,
        ILogger<OpcUaServer> logger)
    {
        _rootManager = rootManager;
        _pathResolver = pathResolver;
        _logger = logger;

        Name = string.Empty;
        Path = string.Empty;
        Status = ServiceStatus.Stopped;
        IsEnabled = true;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (IsEnabled)
        {
            await StartServerAsync(stoppingToken);
            UpdateDiagnostics();
        }

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                // The connector signals its liveness and errors; the rates and counts have no signal and are sampled.
                await _diagnosticsUpdateRequested.WaitAsync(DiagnosticsSampleInterval, stoppingToken);
                UpdateDiagnostics();
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }

        await StopServerAsync(CancellationToken.None);
    }

    public async Task ApplyConfigurationAsync(CancellationToken cancellationToken)
    {
        await StopServerAsync(cancellationToken);
        if (!IsEnabled)
        {
            return;
        }

        if (((IInterceptorSubject)this).Context.IsStartupCompleted())
        {
            await StartServerAsync(cancellationToken);
        }
        else
        {
            // Storages apply configuration under their lock, so waiting for startup here could deadlock, see
            // StartupGateExtensions.WaitForStartupAsync. The stop above also ended the start ExecuteAsync was
            // waiting with, so this one takes its place.
            _ = StartServerAsync(CancellationToken.None);
        }
    }

    private void RequestDiagnosticsUpdate()
    {
        try
        {
            _diagnosticsUpdateRequested.Release();
        }
        catch (SemaphoreFullException)
        {
            // Already requested and not yet consumed, which covers this one.
        }
    }

    private void UpdateDiagnostics()
    {
        if (_serverService is { } service)
        {
            var diagnostics = service.Diagnostics;
            lock (_diagnosticsLock)
            {
                // A stop or restart that ran meanwhile has reset these properties and must not be overwritten.
                if (!ReferenceEquals(_serverService, service))
                {
                    return;
                }

                // Without this, a server whose start keeps failing looks healthy while it never accepts connections.
                IsAcceptingConnections = diagnostics.IsOperational;
                if (Status == ServiceStatus.Running && diagnostics.IsOperational is { } isOperational)
                {
                    StatusMessage = isOperational ? null : diagnostics.LastError?.Message;
                }

                IncomingChangesPerSecond = diagnostics.Throughput.IncomingPerSecond;
                OutgoingChangesPerSecond = diagnostics.Throughput.OutgoingPerSecond;
                ActiveSessionCount = diagnostics.ActiveSessionCount;
            }
        }
    }

    private async Task StartServerAsync(CancellationToken cancellationToken)
    {
        // Read once: a stop cancels it before it takes _serverLock, so a start that finished waiting and gets
        // the lock after a stop sees it canceled.
        var stopToken = Volatile.Read(ref _startWaitCancellation).Token;
        try
        {
            if (!await WaitForStartupAsync(stopToken, cancellationToken))
            {
                return;
            }

            await _serverLock.WaitAsync(cancellationToken);
            try
            {
                if (_serverService is not null)
                {
                    // A concurrent start won; it may have run while this one reported waiting.
                    Status = ServiceStatus.Running;
                    StatusMessage = null;
                    return;
                }

                if (!IsEnabled || stopToken.IsCancellationRequested)
                {
                    Status = ServiceStatus.Stopped;
                    StatusMessage = null;
                    return;
                }

                await CreateServerAsync(cancellationToken);
            }
            finally
            {
                _serverLock.Release();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Status = ServiceStatus.Stopped;
            StatusMessage = null;
        }
        catch (Exception ex)
        {
            Status = ServiceStatus.Error;
            StatusMessage = ex.Message;
            _logger.LogError(ex, "Failed to start OPC UA server");
        }
    }

    /// <summary>
    /// Waits until the root is loaded and startup completed, or the timeout passed. Returns false when
    /// <paramref name="stopToken"/> or <paramref name="cancellationToken"/> ended the wait.
    /// </summary>
    private async Task<bool> WaitForStartupAsync(CancellationToken stopToken, CancellationToken cancellationToken)
    {
        using var waitCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, stopToken);

        if (_serverService is null)
        {
            Status = ServiceStatus.Starting;
            StatusMessage = "Waiting for startup to complete";
        }

        try
        {
            // WaitAsync does not observe the token when the task is already complete, so the
            // cancellation has to be checked in its own right.
            waitCancellation.Token.ThrowIfCancellationRequested();
            await _rootManager.RootLoaded.WaitAsync(waitCancellation.Token);

            // The address space is built once and does not follow subjects attached later, so wait until
            // storages loaded their files, plugin providers loaded their types and storages replaced their placeholders.
            try
            {
                await ((IInterceptorSubject)this).Context
                    .WaitForStartupAsync(CancellationToken.None)
                    .WaitAsync(StartupWaitTimeout, TimeProvider, waitCancellation.Token);
            }
            catch (TimeoutException)
            {
                _logger.LogWarning(
                    "Startup did not complete within {Timeout}, so the OPC UA server for {Path} starts anyway. " +
                    "Subjects that are still loading, such as those of plugins, may be missing; stop and start the server to rebuild its address space.",
                    StartupWaitTimeout, Path);
            }

            return true;
        }
        catch (OperationCanceledException) when (waitCancellation.IsCancellationRequested || _rootManager.RootLoaded.IsCanceled)
        {
            await _serverLock.WaitAsync(CancellationToken.None);
            try
            {
                if (_serverService is null)
                {
                    Status = ServiceStatus.Stopped;
                    StatusMessage = null;
                }
            }
            finally
            {
                _serverLock.Release();
            }

            return false;
        }
    }

    // Callers hold _serverLock.
    private async Task CreateServerAsync(CancellationToken cancellationToken)
    {
        Status = ServiceStatus.Starting;
        StatusMessage = null;

        if (string.IsNullOrEmpty(Path))
        {
            Status = ServiceStatus.Error;
            StatusMessage = "Path is not configured";
            return;
        }

        // Resolve the target subject from path
        var targetSubject = _pathResolver.ResolveSubject(Path, PathStyle.Canonical);
        if (targetSubject == null)
        {
            Status = ServiceStatus.Error;
            StatusMessage = $"Could not resolve subject at path: {Path}";
            return;
        }

        // Build configuration with defaults
        var defaults = new OpcUaServerConfiguration
        {
            ValueConverter = new OpcUaValueConverter()
        };

        var configuration = new OpcUaServerConfiguration
        {
            ValueConverter = new OpcUaValueConverter(),
            Mapper = new OpcUaCompositeMapper(
                new OpcUaPathProviderMapper(new StateAttributeOpcUaPathProvider()),
                new OpcUaAttributeMapper()),
            ApplicationName = ApplicationName ?? defaults.ApplicationName,
            NamespaceUri = NamespaceUri ?? defaults.NamespaceUri,
            RootName = RootName,
            BaseAddress = BaseAddress ?? defaults.BaseAddress,
            CleanCertificateStore = CleanCertificateStore ?? defaults.CleanCertificateStore,
            BufferTime = BufferTimeMs.HasValue ? TimeSpan.FromMilliseconds(BufferTimeMs.Value) : defaults.BufferTime,
        };

        // Separate from the client store, so trusting a certificate for one does not trust it for the other.
        if (OpcUaCertificateStoreLocation.Resolve(this, "Server") is { } certificateStorePath)
        {
            configuration.CertificateStoreBasePath = certificateStorePath;
        }

        var serverService = targetSubject.CreateOpcUaServer(configuration, _logger);
        try
        {
            await this.AttachHostedServiceAsync(serverService, cancellationToken);
        }
        catch
        {
            // A failed or canceled start can leave the service registered with the host, possibly still starting.
            try
            {
                await this.DetachHostedServiceAsync(serverService, CancellationToken.None);
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Failed to detach the OPC UA server that did not start");
            }

            throw;
        }

        serverService.Diagnostics.Changed += RequestDiagnosticsUpdate;
        _serverService = serverService;

        Status = ServiceStatus.Running;

        // The status message follows the diagnostics only while the status is Running, so a signal raised before was ignored.
        RequestDiagnosticsUpdate();
        _logger.LogInformation("OPC UA server started for path: {Path}", Path);
    }

    private async Task StopServerAsync(CancellationToken cancellationToken)
    {
        await Interlocked.Exchange(ref _startWaitCancellation, new CancellationTokenSource()).CancelAsync();

        await _serverLock.WaitAsync(cancellationToken);
        try
        {
            await DetachServerAsync(cancellationToken);
        }
        finally
        {
            _serverLock.Release();
        }
    }

    // Callers hold _serverLock.
    private async Task DetachServerAsync(CancellationToken cancellationToken)
    {
        if (_serverService is { } serverService)
        {
            try
            {
                Status = ServiceStatus.Stopping;
                await this.DetachHostedServiceAsync(serverService, cancellationToken);
                _logger.LogInformation("OPC UA server stopped");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to stop OPC UA server");
            }
            finally
            {
                serverService.Diagnostics.Changed -= RequestDiagnosticsUpdate;
                lock (_diagnosticsLock)
                {
                    _serverService = null;
                    Status = ServiceStatus.Stopped;
                    StatusMessage = null;
                    IsAcceptingConnections = null;
                    IncomingChangesPerSecond = null;
                    OutgoingChangesPerSecond = null;
                    ActiveSessionCount = null;
                }
            }
        }
    }

}
