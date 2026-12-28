using HomeBlaze.Services;
using HomeBlaze.Services.Messaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Namotion.Interceptor;
using Namotion.Interceptor.Hosting;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;

namespace HomeBlaze.OpcUa.Tests;

/// <summary>
/// Runs OPC UA subjects below a loaded <see cref="OpcUaTestRoot"/>, with the certificate stores in a temporary folder.
/// </summary>
internal sealed class OpcUaTestHost : IAsyncDisposable
{
    private readonly string _dataDirectory;
    private readonly ServiceProvider _provider;
    private readonly IHostedService _handler;
    private readonly RootManager _rootManager;
    private readonly SubjectPathResolver _pathResolver;

    private OpcUaTestHost(string dataDirectory, ServiceProvider provider, IHostedService handler, RootManager rootManager, SubjectPathResolver pathResolver)
    {
        _dataDirectory = dataDirectory;
        _provider = provider;
        _handler = handler;
        _rootManager = rootManager;
        _pathResolver = pathResolver;
    }

    /// <summary>
    /// Gets or sets the diagnostics sample interval of the subjects added next. The default is longer than any test, so
    /// only a signal of the connector updates their properties.
    /// </summary>
    public TimeSpan DiagnosticsSampleInterval { get; set; } = TimeSpan.FromHours(1);

    public static async Task<OpcUaTestHost> StartAsync()
    {
        var dataDirectory = Directory.CreateTempSubdirectory("opcua-tests-").FullName;
        var configurationPath = Path.Combine(dataDirectory, "Root.json");
        await File.WriteAllTextAsync(configurationPath, $$"""{ "$type": "{{typeof(OpcUaTestRoot).FullName}}" }""");
        var configuration = new Mock<IConfiguration>();
        configuration.Setup(instance => instance["HomeBlaze:RootConfigFile"]).Returns(configurationPath);

        var services = new ServiceCollection().AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry().WithHostedServices(services);
        var provider = services.BuildServiceProvider();

        var typeProvider = new TypeProvider();
        typeProvider.AddTypes([typeof(OpcUaTestRoot)]);
        RootManager? rootManager = null;
        var pathResolver = new SubjectPathResolver(context, () => rootManager!.Root);
        rootManager = new RootManager(
            new SubjectTypeRegistry(typeProvider), new ConfigurableSubjectSerializer(typeProvider, provider), context, pathResolver,
            new EventBus(), configuration.Object);

        var handler = Assert.Single(provider.GetServices<IHostedService>());
        await handler.StartAsync(CancellationToken.None);
        await rootManager.StartAsync(CancellationToken.None);
        await rootManager.RootLoaded.WaitAsync(TestTimeouts.Default);
        return new OpcUaTestHost(dataDirectory, provider, handler, rootManager, pathResolver);
    }

    public OpcUaServer AddServer(int port)
    {
        var server = new OpcUaServer(_rootManager, _pathResolver, NullLogger<OpcUaServer>.Instance)
        {
            Path = "/",
            BaseAddress = GetServerUrl(port),
            DiagnosticsSampleInterval = DiagnosticsSampleInterval
        };
        ((OpcUaTestRoot)_rootManager.Root!).Server = server;
        return server;
    }

    public OpcUaClient AddClient(int port)
    {
        var client = new OpcUaClient(NullLogger<OpcUaClient>.Instance)
        {
            ServerUrl = GetServerUrl(port),
            AcceptUntrustedServerCertificates = true,
            DiagnosticsSampleInterval = DiagnosticsSampleInterval
        };
        ((OpcUaTestRoot)_rootManager.Root!).Client = client;
        return client;
    }

    public static string GetServerUrl(int port) => $"opc.tcp://localhost:{port}/";

    public async ValueTask DisposeAsync()
    {
        await _handler.StopAsync(CancellationToken.None);
        _rootManager.Dispose();
        await _provider.DisposeAsync();
        Directory.Delete(_dataDirectory, recursive: true);
    }
}
