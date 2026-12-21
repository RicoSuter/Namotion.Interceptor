using HomeBlaze.Abstractions;
using HomeBlaze.Services;
using HomeBlaze.Services.Messaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Interceptors;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.OpcUa.Tests;

/// <summary>
/// The host, context and graph these tests share. The context is the application's own,
/// <see cref="SubjectContextFactory"/>, so nothing here can agree with the wrappers about a contract
/// the application does not have. The root configuration lives in a temporary directory of its own, which
/// the root manager serves as the data directory, so the certificate stores are kept there as well.
/// </summary>
internal sealed class OpcUaTestHost : IAsyncDisposable
{
    /// <summary>
    /// A port nothing listens on. The client source retries a refused connection rather than failing its
    /// start, so every state the wrapper can reach is reachable without an OPC UA server. Deliberately
    /// not 4840: a stray server on the default port would make these tests talk to it.
    /// </summary>
    public const string DeadServerUrl = "opc.tcp://127.0.0.1:14841/";

    private readonly IHost _host;
    private readonly ServiceProvider _serializerServices;
    private readonly string _dataDirectory;
    private readonly string _rootConfigurationPath;
    private bool _hostStopped;

    private OpcUaTestHost(IHost host, ServiceProvider serializerServices, string dataDirectory)
    {
        _host = host;
        _serializerServices = serializerServices;
        _dataDirectory = dataDirectory;
        _rootConfigurationPath = GetRootConfigurationPath(dataDirectory);
    }

    public required IInterceptorSubjectContext Context { get; init; }

    /// <summary>The subject that owns the graph slot a wrapper is put into and taken out of.</summary>
    public required WrapperContainer Container { get; init; }

    public required RootManager RootManager { get; init; }

    public required SubjectPathResolver PathResolver { get; init; }

    public required PropertyWriteSeam WriteSeam { get; init; }

    /// <summary>
    /// The diagnostics sample interval of the wrappers created next, unless a test passes its own. The
    /// default is longer than any test, so only a change signal of the connector updates their
    /// diagnostics.
    /// </summary>
    public TimeSpan DiagnosticsSampleInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>
    /// Starts a host over the application's context.
    /// </summary>
    public static Task<OpcUaTestHost> StartAsync(Action<IInterceptorSubjectContext>? configureContext = null)
    {
        return StartCoreAsync(configureContext);
    }

    /// <summary>
    /// Completes <see cref="RootManager.RootLoaded"/> the only way the application can: by running the
    /// manager's own <c>ExecuteAsync</c> over a configuration file. The server wrapper awaits that task
    /// from its start path, so a stand-in would have to re-implement the very ordering the wrapper
    /// depends on.
    /// </summary>
    public async Task LoadRootAsync()
    {
        await RootManager.StartAsync(CancellationToken.None);
        await RootManager.RootLoaded;
    }

    /// <summary>
    /// Faults <see cref="RootManager.RootLoaded"/> the way the application can: by running the manager
    /// over a configuration file that is not there.
    /// </summary>
    public async Task FailRootLoadAsync()
    {
        File.Delete(_rootConfigurationPath);

        // Whether the manager's own start surfaces the failure depends on the runtime, so either await
        // may be the one that throws.
        try
        {
            await RootManager.StartAsync(CancellationToken.None);
            await RootManager.RootLoaded;
        }
        catch (FileNotFoundException)
        {
            return;
        }

        throw new InvalidOperationException("The root load did not fault on the missing configuration file.");
    }

    /// <summary>
    /// A client whose diagnostics sample can be made fast enough to observe. Null takes
    /// <see cref="DiagnosticsSampleInterval"/>.
    /// </summary>
    public OpcUaClient CreateClient(
        string? serverUrl = DeadServerUrl, bool isEnabled = true, TimeSpan? diagnosticsSampleInterval = null)
    {
        return new OpcUaClient(NullLogger<OpcUaClient>.Instance)
        {
            Name = "Test client",
            ServerUrl = serverUrl ?? string.Empty,
            IsEnabled = isEnabled,

            // The servers here create their certificates on the fly, so no client store trusts them.
            AcceptUntrustedServerCertificates = true,
            DiagnosticsSampleInterval = diagnosticsSampleInterval ?? DiagnosticsSampleInterval
        };
    }

    /// <summary>
    /// A server whose address is deliberately not the 4840 default unless a test passes its own: the
    /// OPC UA integration suite hardcodes that port, and a stray listener there fails that suite in a way
    /// that looks like everything except a port conflict. Null takes <see cref="DiagnosticsSampleInterval"/>.
    /// </summary>
    public OpcUaServer CreateServer(
        string path,
        bool isEnabled = true,
        TimeSpan? diagnosticsSampleInterval = null,
        TimeSpan? rootLoadWaitTimeout = null,
        string baseAddress = "opc.tcp://127.0.0.1:14842/")
    {
        return new OpcUaServer(RootManager, PathResolver, NullLogger<OpcUaServer>.Instance, rootLoadWaitTimeout)
        {
            Name = "Test server",
            Path = path,
            IsEnabled = isEnabled,
            BaseAddress = baseAddress,
            DiagnosticsSampleInterval = diagnosticsSampleInterval ?? DiagnosticsSampleInterval
        };
    }

    /// <summary>
    /// Puts an enabled server into the graph that exposes the root on <paramref name="port"/>. The root
    /// has to be loaded, see <see cref="LoadRootAsync"/>, or the server's start waits for it.
    /// </summary>
    public OpcUaServer AddServer(int port)
    {
        var server = CreateServer("/", baseAddress: GetServerUrl(port));
        Container.Server = server;
        return server;
    }

    /// <summary>Puts an enabled client into the graph that connects to <paramref name="port"/>.</summary>
    public OpcUaClient AddClient(int port)
    {
        var client = CreateClient(GetServerUrl(port));
        Container.Client = client;
        return client;
    }

    public static string GetServerUrl(int port) => $"opc.tcp://localhost:{port}/";

    /// <summary>
    /// Waits for a wrapper to report <paramref name="expected"/>. The hosting handler starts and stops
    /// both wrappers on its own queue, so a status has to be waited for rather than read straight after
    /// the graph write that triggers it.
    /// </summary>
    public static Task WaitForStatusAsync(Func<ServiceStatus> status, ServiceStatus expected)
    {
        return AsyncTestHelpers.WaitUntilAsync(
            () => status() == expected,
            message: $"The wrapper did not reach {expected}.");
    }

    /// <summary>
    /// Waits for the hosting handler to have started a wrapper that entered the graph. A start request
    /// issued before that finds no run to start a connector in. The base start sets
    /// <see cref="BackgroundService.ExecuteTask"/> after the wrapper's own start has run, so the task
    /// being there proves it has.
    /// </summary>
    public static Task WaitForWrapperStartedAsync(BackgroundService wrapper)
    {
        return AsyncTestHelpers.WaitUntilAsync(
            () => wrapper.ExecuteTask is not null,
            message: "The handler did not start the wrapper.");
    }

    /// <summary>
    /// Waits for a client to report a running instance and to have published that instance's
    /// diagnostics. The status is written first and the numbers follow it through the whole interceptor
    /// chain, so a test that waits for Running alone and then reads a number can land in between.
    /// </summary>
    public static Task WaitForRunningClientAsync(OpcUaClient client)
    {
        return AsyncTestHelpers.WaitUntilAsync(
            () => client.Status == ServiceStatus.Running && client.TotalReconnections is not null,
            message: "The client did not report a running instance with its diagnostics.");
    }

    /// <summary>
    /// Stops the host. Tests that need the drained host behavior call this themselves; disposal is
    /// idempotent against it.
    /// </summary>
    public async Task StopHostAsync()
    {
        if (!_hostStopped)
        {
            _hostStopped = true;
            await _host.StopAsync();
        }
    }

    public async ValueTask DisposeAsync()
    {
        // Before the host stop: anything still armed on the seam would hold or fail a write the
        // shutdown is waiting for.
        WriteSeam.ArmBeforeWrite(null);
        WriteSeam.ArmAfterWrite(null);

        await StopHostAsync();
        await RootManager.StopAsync(CancellationToken.None);
        RootManager.Dispose();
        _host.Dispose();
        await _serializerServices.DisposeAsync();

        Directory.Delete(_dataDirectory, recursive: true);
    }

    private static async Task<OpcUaTestHost> StartCoreAsync(
        Action<IInterceptorSubjectContext>? configureContext)
    {
        // Defaults off for the reason the hosting suite gives: they watch appsettings.json, and a host
        // per test accumulates those watchers until the operating system refuses another one.
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Services.AddLogging();

        var dataDirectory = Directory.CreateTempSubdirectory("homeblaze-opcua-tests-").FullName;
        var rootConfigurationPath = WriteRootConfigurationFile(dataDirectory);
        builder.Configuration.AddInMemoryCollection(
            new Dictionary<string, string?> { ["HomeBlaze:RootConfigFile"] = rootConfigurationPath });

        var context = SubjectContextFactory.Create(builder.Services);

        var writeSeam = new PropertyWriteSeam();
        context.WithService<IWriteInterceptor>(() => writeSeam, _ => false);
        configureContext?.Invoke(context);

        var typeProvider = new TypeProvider();
        typeProvider.AddTypes([typeof(TestRoot)]);

        var serializerServices = new ServiceCollection().BuildServiceProvider();
        var rootManager = default(RootManager);
        var pathResolver = new SubjectPathResolver(context, () => rootManager?.Root);
        rootManager = new RootManager(
            new SubjectTypeRegistry(typeProvider),
            new ConfigurableSubjectSerializer(typeProvider, serializerServices),
            context,
            pathResolver,
            new EventBus(),
            builder.Configuration);

        var host = builder.Build();
        await host.StartAsync();

        // After the host, so the container's attach runs against a handler that is already open for
        // business rather than queueing behind host startup.
        var container = new WrapperContainer(context);

        return new OpcUaTestHost(host, serializerServices, dataDirectory)
        {
            Context = context,
            Container = container,
            RootManager = rootManager,
            PathResolver = pathResolver,
            WriteSeam = writeSeam
        };
    }

    private static string GetRootConfigurationPath(string dataDirectory) => Path.Combine(dataDirectory, "Root.json");

    private static string WriteRootConfigurationFile(string dataDirectory)
    {
        var path = GetRootConfigurationPath(dataDirectory);
        File.WriteAllText(path, $$"""
            {
              "$type": "{{typeof(TestRoot).FullName}}",
              "name": "root"
            }
            """);

        return path;
    }
}
