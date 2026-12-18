using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Attributes;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor.Dynamic;
using Namotion.Interceptor.Hosting;
using Namotion.Interceptor.OpcUa;
using Namotion.Interceptor.OpcUa.Client;
using System.Text;
using Namotion.Interceptor.Registry.Attributes;
using Opc.Ua;

namespace HomeBlaze.OpcUa;

/// <summary>
/// OPC UA client subject that connects to an OPC UA server and discovers its address space dynamically.
/// </summary>
[Category("Integrations")]
[Description("Connects to an OPC UA server and discovers properties dynamically")]
[DisplayName("OPC UA client")]
[SubjectIcon("Cable")]
[InterceptorSubject]
public partial class OpcUaClient : BackgroundService, IConfigurable, ITitleProvider, IIconProvider
{
    private static readonly TimeSpan DiagnosticsSampleInterval = TimeSpan.FromSeconds(10);

    private readonly ILogger<OpcUaClient> _logger;

    // Taken by UpdateDiagnostics and by the reset in StopClientAsync, so a stopped client is never given diagnostics again.
    private readonly Lock _diagnosticsLock = new();

    // Wakes the loop of ExecuteAsync. Never disposed, which a semaphore only needs for its wait handle, because a connector
    // or the timer may still signal it while this subject is disposed.
    private readonly SemaphoreSlim _diagnosticsUpdateRequested = new(0, 1);

    private IOpcUaSubjectClientSource? _clientSource;

    /// <summary>
    /// Gets the clock of the diagnostics sample interval. Only tests replace it.
    /// </summary>
    internal TimeProvider Clock { get; init; } = TimeProvider.System;

    // Configuration properties

    /// <summary>
    /// Display name of the client.
    /// </summary>
    [Configuration]
    public partial string Name { get; set; }

    /// <summary>
    /// OPC UA server endpoint URL (e.g., "opc.tcp://localhost:4840").
    /// </summary>
    [Configuration]
    public partial string ServerUrl { get; set; }

    /// <summary>
    /// Optional root path to start browsing from under the Objects folder (use / as delimiter, e.g. "Machines/MyMachine").
    /// </summary>
    [Configuration]
    public partial string? RootPath { get; set; }

    /// <summary>
    /// Optional username for OPC UA server authentication. When empty, anonymous authentication is used.
    /// </summary>
    [Configuration]
    public partial string? Username { get; set; }

    /// <summary>
    /// Optional password for OPC UA server authentication.
    /// </summary>
    [Configuration(IsSecret = true)]
    public partial string? Password { get; set; }

    /// <summary>
    /// Whether server certificates that are not in this client's trusted certificate store are accepted. Leave it
    /// off and trust the server's certificate instead, unless the network is trusted. A rejected certificate is
    /// written to the client's rejected store and shown in the status message.
    /// </summary>
    [Configuration]
    public partial bool AcceptUntrustedServerCertificates { get; set; }

    /// <summary>
    /// Default sampling interval in milliseconds for monitored items.
    /// Null uses the server default. 0 enables exception-based monitoring (immediate reporting).
    /// </summary>
    [Configuration]
    public partial int? SamplingInterval { get; set; }

    /// <summary>
    /// Whether the client is enabled and should auto-start on application startup.
    /// </summary>
    [Configuration]
    [State(Position = 0)]
    public partial bool IsEnabled { get; set; }

    // State properties

    /// <summary>
    /// Current client status.
    /// </summary>
    [State]
    public partial ServiceStatus Status { get; set; }

    /// <summary>
    /// Error message when Status is Error, or the last connection error while the client is running but not connected.
    /// </summary>
    [State]
    public partial string? StatusMessage { get; set; }

    /// <summary>
    /// Whether the client is currently connected. Null when not running or before the client has
    /// reported its liveness.
    /// </summary>
    [State]
    public partial bool? IsConnected { get; set; }

    /// <summary>
    /// Average incoming changes per second (server to client). Null when not running.
    /// </summary>
    [State]
    [Category("Statistics")]
    public partial double? IncomingChangesPerSecond { get; set; }

    /// <summary>
    /// Average outgoing changes per second (client to server). Null when not running.
    /// </summary>
    [State]
    [Category("Statistics")]
    public partial double? OutgoingChangesPerSecond { get; set; }

    /// <summary>
    /// Number of monitored items in the client. Null when not running.
    /// </summary>
    [State]
    [Category("Statistics")]
    public partial double? MonitoredItemCount { get; set; }

    /// <summary>
    /// Number of items using polling fallback. Null when not running.
    /// </summary>
    [State]
    [Category("Statistics")]
    public partial int? PollingItemCount { get; set; }

    /// <summary>
    /// Number of writes queued for retry during disconnection. Null when not running.
    /// </summary>
    [State]
    [Category("Statistics")]
    public partial int? PendingWriteCount { get; set; }

    /// <summary>
    /// Total number of reconnections since start. Null when not running.
    /// </summary>
    [State(IsCumulative = true)]
    [Category("Statistics")]
    public partial long? TotalReconnections { get; set; }

    /// <summary>
    /// Dynamic root subject containing discovered OPC UA properties.
    /// Recreated on each connection to provide a clean slate.
    /// </summary>
    [State]
    public partial DynamicSubject? Root { get; set; }

    // Operations

    /// <summary>
    /// Starts the OPC UA client and enables auto-start on next application startup.
    /// </summary>
    [Operation(Title = "Start", Position = 1, Icon = "Start", RequiresConfirmation = true)]
    public Task StartAsync()
    {
        IsEnabled = true;
        return StartClientAsync(CancellationToken.None);
    }

    [Derived]
    [PropertyAttribute("Start", KnownAttributes.IsEnabled)]
    public bool Start_IsEnabled => Status == ServiceStatus.Stopped || Status == ServiceStatus.Error;

    /// <summary>
    /// Stops the OPC UA client and disables auto-start on next application startup.
    /// </summary>
    [Operation(Title = "Stop", Position = 2, Icon = "Stop", RequiresConfirmation = true)]
    public Task StopAsync()
    {
        IsEnabled = false;
        return StopClientAsync(CancellationToken.None);
    }

    [Derived]
    [PropertyAttribute("Stop", KnownAttributes.IsEnabled)]
    public bool Stop_IsEnabled => Status is ServiceStatus.Running or ServiceStatus.Starting;

    // Interface implementations

    public string? Title => Name;

    public string? IconName => "Cable";

    [Derived]
    public string? IconColor => Status == ServiceStatus.Running && IsConnected == true ? "Success" : null;

    public OpcUaClient(ILogger<OpcUaClient> logger)
    {
        _logger = logger;

        Name = string.Empty;
        ServerUrl = string.Empty;
        Status = ServiceStatus.Stopped;
        IsEnabled = true;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (IsEnabled)
        {
            await StartClientAsync(stoppingToken);
            UpdateDiagnostics();
        }

        try
        {
            // The connector signals its liveness and errors; the rates and counts have no signal and are sampled.
            using var sampleTimer = Clock.CreateTimer(
                static state => ((OpcUaClient)state!).RequestDiagnosticsUpdate(), this, DiagnosticsSampleInterval, DiagnosticsSampleInterval);
            while (!stoppingToken.IsCancellationRequested)
            {
                await _diagnosticsUpdateRequested.WaitAsync(stoppingToken);
                UpdateDiagnostics();
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }

        await StopClientAsync(CancellationToken.None);
    }

    public async Task ApplyConfigurationAsync(CancellationToken cancellationToken)
    {
        await StopClientAsync(cancellationToken);
        await StartClientAsync(cancellationToken);
    }

    // Runs on the connector's threads and the sample timer's.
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
        if (_clientSource is { } source)
        {
            var diagnostics = source.Diagnostics;
            lock (_diagnosticsLock)
            {
                // A stop or restart that ran meanwhile has reset these properties and must not be overwritten.
                if (!ReferenceEquals(_clientSource, source))
                {
                    return;
                }

                IsConnected = diagnostics.IsOperational;

                // Without this, a rejected server certificate leaves the client looking healthy while it never connects.
                if (Status == ServiceStatus.Running && diagnostics.IsOperational is { } isOperational)
                {
                    StatusMessage = isOperational ? null : diagnostics.LastError?.Message;
                }

                IncomingChangesPerSecond = diagnostics.Throughput.IncomingPerSecond;
                OutgoingChangesPerSecond = diagnostics.Throughput.OutgoingPerSecond;
                MonitoredItemCount = diagnostics.MonitoredItemCount;
                PollingItemCount = diagnostics.Polling?.ItemCount ?? 0;
                PendingWriteCount = diagnostics.OutboundRetries.Depth;
                TotalReconnections = diagnostics.Reconnects.TotalAttempts;
            }
        }
    }

    private async Task StartClientAsync(CancellationToken cancellationToken)
    {
        try
        {
            Status = ServiceStatus.Starting;
            StatusMessage = null;

            if (string.IsNullOrEmpty(ServerUrl))
            {
                Status = ServiceStatus.Error;
                StatusMessage = "Server URL is not configured";
                return;
            }

            var rootPathSegments = RootPath?.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var root = new OpcUaDynamicSubject(rootPathSegments is { Length: > 0 } ? rootPathSegments[^1] : "Root");
            Root = root;

            var configuration = new OpcUaClientConfiguration
            {
                ServerUrl = ServerUrl,
                RootPath = rootPathSegments,
                DefaultSamplingInterval = SamplingInterval,
                TypeResolver = new HomeBlazeOpcUaTypeResolver(_logger),
                ValueConverter = new OpcUaValueConverter(),
                SubjectFactory = new HomeBlazeOpcUaSubjectFactory(),
                CreateUserIdentity = !string.IsNullOrEmpty(Username) && !string.IsNullOrEmpty(Password)
                    ? _ => Task.FromResult(new UserIdentity(Username, Encoding.UTF8.GetBytes(Password)))
                    : null,
                AutoAcceptUntrustedCertificates = AcceptUntrustedServerCertificates,
            };

            if (OpcUaCertificateStoreLocation.Resolve(this, "Client") is { } certificateStorePath)
            {
                configuration.CertificateStoreBasePath = certificateStorePath;
            }

            _clientSource = root.CreateOpcUaClientSource(configuration, _logger);
            _clientSource.Diagnostics.Changed += RequestDiagnosticsUpdate;
            await this.AttachHostedServiceAsync(_clientSource, cancellationToken);

            Status = ServiceStatus.Running;

            // The status message follows the diagnostics only while the status is Running, so a signal raised before was ignored.
            RequestDiagnosticsUpdate();
            _logger.LogInformation("OPC UA client started for server: {ServerUrl}", ServerUrl);
        }
        catch (Exception ex)
        {
            Status = ServiceStatus.Error;
            StatusMessage = ex.Message;
            _logger.LogError(ex, "Failed to start OPC UA client");
        }
    }

    private async Task StopClientAsync(CancellationToken cancellationToken)
    {
        if (_clientSource != null)
        {
            var clientSource = _clientSource;
            try
            {
                Status = ServiceStatus.Stopping;
                await this.DetachHostedServiceAsync(clientSource, cancellationToken);
                _logger.LogInformation("OPC UA client stopped");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to stop OPC UA client");
            }
            finally
            {
                clientSource.Diagnostics.Changed -= RequestDiagnosticsUpdate;

                // Detaching only stops the hosted service; the source also owns a lifecycle
                // subscription and a SemaphoreSlim that are released only on dispose. Without
                // this, every start/stop cycle leaks one of each (a new source is created on
                // each StartClientAsync).
                if (clientSource is IAsyncDisposable disposable)
                {
                    try
                    {
                        await disposable.DisposeAsync();
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Failed to dispose OPC UA client source");
                    }
                }

                Root = null;
                lock (_diagnosticsLock)
                {
                    _clientSource = null;
                    Status = ServiceStatus.Stopped;
                    StatusMessage = null;
                    IsConnected = null;
                    MonitoredItemCount = null;
                    PollingItemCount = null;
                    PendingWriteCount = null;
                    TotalReconnections = null;
                    IncomingChangesPerSecond = null;
                    OutgoingChangesPerSecond = null;
                }
            }
        }
    }
}
