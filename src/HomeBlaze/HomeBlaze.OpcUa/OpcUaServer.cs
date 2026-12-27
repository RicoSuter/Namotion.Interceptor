using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Connectors.Diagnostics;
using Namotion.Interceptor.OpcUa;
using Namotion.Interceptor.OpcUa.Mapping;
using Namotion.Interceptor.OpcUa.Server;
using Namotion.Interceptor.Registry.Attributes;

namespace HomeBlaze.OpcUa;

/// <summary>
/// OPC UA server subject that exposes other subjects via OPC UA protocol.
/// </summary>
/// <remarks>
/// Owns its server connector for the duration of its own run: the connector is started and stopped by
/// this subject's start, stop and configuration paths, never by the hosting graph.
/// </remarks>
[Category("Integrations")]
[Description("Exposes subjects via OPC UA protocol")]
[DisplayName("OPC UA server")]
[SubjectIcon("Dns")]
[InterceptorSubject]
public partial class OpcUaServer
    : BackgroundService, IConfigurable, ITitleProvider, IIconProvider, IServerSubject,
      IDataDirectoryOwner, IConnectorOwner<IOpcUaSubjectServer>
{
    private static readonly TimeSpan DefaultRootLoadWaitTimeout = TimeSpan.FromSeconds(10);

    private readonly RootManager _rootManager;
    private readonly SubjectPathResolver _pathResolver;
    private readonly ILogger<OpcUaServer> _logger;

    /// <summary>The connector this wrapper owns for the duration of its own run.</summary>
    private readonly OwnedConnectorHost<IOpcUaSubjectServer> _connectorHost;

    /// <summary>The data folder, or null when the context hands out none. Set by every start.</summary>
    private string? _dataDirectory;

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

    /// <summary>
    /// Id of the folder in the data directory that keeps this server's certificate store. Assigned on its first start.
    /// </summary>
    [Configuration]
    public partial string? DataDirectoryId { get; set; }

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
        return _connectorHost.StartAsync(CancellationToken.None);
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
        return _connectorHost.StopAsync(CancellationToken.None);
    }

    [Derived]
    [PropertyAttribute("Stop", KnownAttributes.IsEnabled)]
    public bool Stop_IsEnabled => Status is ServiceStatus.Running or ServiceStatus.Starting;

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

    public OpcUaServer(RootManager rootManager, SubjectPathResolver pathResolver, ILogger<OpcUaServer> logger)
    {
        _rootManager = rootManager;
        _pathResolver = pathResolver;
        _logger = logger;
        _connectorHost = new OwnedConnectorHost<IOpcUaSubjectServer>(this, logger);

        Name = string.Empty;
        Path = string.Empty;
        Status = ServiceStatus.Stopped;
        IsEnabled = true;
    }

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await _connectorHost.StartRunAsync(cancellationToken);
        await base.StartAsync(cancellationToken);
    }

    public override Task StopAsync(CancellationToken cancellationToken)
    {
        return _connectorHost.StopRunAsync(base.StopAsync, cancellationToken);
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        return _connectorHost.RunAsync(stoppingToken);
    }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken)
    {
        return _connectorHost.ApplyConfigurationAsync(cancellationToken);
    }

    /// <summary>
    /// Gets how often the diagnostics without a change signal are read, such as the throughput rates. Only tests replace it.
    /// </summary>
    internal TimeSpan DiagnosticsSampleInterval
    {
        get => _connectorHost.DiagnosticsSampleInterval;
        init => _connectorHost.DiagnosticsSampleInterval = value;
    }

    /// <summary>
    /// Gets how long a start waits for the root before it fails. Only tests replace it.
    /// </summary>
    internal TimeSpan RootLoadWaitTimeout { get; init; } = DefaultRootLoadWaitTimeout;

    /// <summary>The running server connector, or null. Test only.</summary>
    internal IOpcUaSubjectServer? Connector => _connectorHost.Current;

    // Connector host callbacks

    string IConnectorOwner<IOpcUaSubjectServer>.LogName => "OPC UA server";

    string IConnectorOwner<IOpcUaSubjectServer>.LogTarget => Path;

    string? IConnectorOwner<IOpcUaSubjectServer>.GetConfigurationError()
    {
        return string.IsNullOrEmpty(Path) ? "Path is not configured" : null;
    }

    async ValueTask<bool> IConnectorOwner<IOpcUaSubjectServer>.WaitUntilStartableAsync(CancellationToken cancellationToken)
    {
        try
        {
            // WaitAsync does not observe the token when the task is already complete, so the caller's
            // cancellation has to be checked in its own right.
            if (cancellationToken.IsCancellationRequested)
            {
                return false;
            }

            // Bounded, so that a root that never loads is reported as an error.
            await _rootManager.RootLoaded.WaitAsync(RootLoadWaitTimeout, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || _rootManager.RootLoaded.IsCanceled)
        {
            return false;
        }
        catch (TimeoutException) when (!_rootManager.RootLoaded.IsFaulted)
        {
            // The root can finish loading between the timeout firing and this filter running.
            if (!_rootManager.RootLoaded.IsCompletedSuccessfully)
            {
                throw new InvalidOperationException(
                    $"The root manager did not load within {RootLoadWaitTimeout.TotalSeconds:F0} seconds, so the path could not be resolved: {Path}");
            }
        }

        // The request is abandoned on cancellation: it may be writing the new id through the storage whose
        // worker is applying the edit that cancels it.
        _dataDirectory = await this.GetDataDirectoryAsync(cancellationToken).WaitAsync(cancellationToken);
        return true;
    }

    IOpcUaSubjectServer IConnectorOwner<IOpcUaSubjectServer>.CreateInstance()
    {
        // Only reached once the start has waited for the root, so the path resolves against the loaded
        // graph. Re-resolved on every start rather than captured: the graph may have replaced the subject
        // at that path since the previous one.
        var targetSubject = _pathResolver.ResolveSubject(Path, PathStyle.Canonical)
            ?? throw new InvalidOperationException($"Could not resolve subject at path: {Path}");

        return targetSubject.CreateOpcUaServer(CreateServerConfiguration(), _logger);
    }

    /// <summary>Creates the configuration of the next server.</summary>
    internal OpcUaServerConfiguration CreateServerConfiguration()
    {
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

        // Per instance, so a certificate trusted for this server is not trusted by any other connector.
        if (_dataDirectory is not null)
        {
            configuration.CertificateStoreBasePath = System.IO.Path.Combine(_dataDirectory, "Pki");
        }

        return configuration;
    }

    ConnectorDiagnostics IConnectorOwner<IOpcUaSubjectServer>.GetDiagnostics(IOpcUaSubjectServer server)
    {
        return server.Diagnostics;
    }

    void IConnectorOwner<IOpcUaSubjectServer>.ApplyDiagnostics(IOpcUaSubjectServer server)
    {
        var diagnostics = server.Diagnostics;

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

    void IConnectorOwner<IOpcUaSubjectServer>.ResetDiagnostics()
    {
        IsAcceptingConnections = null;
        IncomingChangesPerSecond = null;
        OutgoingChangesPerSecond = null;
        ActiveSessionCount = null;
    }
}
