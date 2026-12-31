using System.Net;
using System.Text;
using HomeBlaze.Abstractions.Discovery;
using HomeBlaze.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Devices.Nuki;

namespace HomeBlaze.E2E.Tests.Infrastructure;

/// <summary>
/// A <see cref="WebApplicationFactory{TEntryPoint}"/> that runs the application in one Kestrel host on a free port,
/// because Playwright needs a real HTTP endpoint. <see cref="WebApplicationFactory{TEntryPoint}.Services"/> belongs to
/// that host.
/// </summary>
/// <typeparam name="TProgram">The entry point class (usually Program)</typeparam>
public class WebTestingHostFactory<TProgram> : WebApplicationFactory<TProgram>
    where TProgram : class
{
    private readonly IReadOnlyCollection<Type> _testTypes;
    private readonly string _authenticationDatabasePath;
    private readonly IReadOnlyDictionary<string, string>? _settings;

    private int _startedHostCount;

    /// <param name="testTypes">Subject and component types of the tests that the server has to know.</param>
    /// <param name="authenticationDatabasePath">The path of the authentication database, which the server creates and seeds when missing.</param>
    /// <param name="settings">Settings that replace those of the tests and of the application.</param>
    public WebTestingHostFactory(
        IReadOnlyCollection<Type> testTypes, string authenticationDatabasePath, IReadOnlyDictionary<string, string>? settings = null)
    {
        _testTypes = testTypes;
        _authenticationDatabasePath = authenticationDatabasePath;
        _settings = settings;
        UseKestrel(0);
    }

    /// <summary>
    /// The warnings and errors that the server logs.
    /// </summary>
    public ServerLogRecorder ServerLog { get; } = new();

    /// <summary>
    /// The base address of the server, with a trailing slash. Starts the server.
    /// </summary>
    public string ServerAddress
    {
        get
        {
            StartServer();
            return ClientOptions.BaseAddress.AbsoluteUri;
        }
    }

    /// <summary>
    /// The number of hosts of the application that this factory started.
    /// </summary>
    public int StartedHostCount => Volatile.Read(ref _startedHostCount);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        // Use test-specific root configuration to avoid loading HomeBlaze's Data folder
        builder.UseSetting("HomeBlaze:RootConfigFile", "testRoot.json");

        // Outside the test data, so that every server starts with a database of its own, seeded with the administrator.
        builder.UseSetting("Authentication:Database", _authenticationDatabasePath);

        // The browser contexts of the tests name a client address of their own in X-Forwarded-For, so that the rate limits
        // per address of signing in and of starting the app count each context as the separate client it stands for.
        builder.UseSetting("Authentication:ForwardedHeadersKnownProxies:0", "127.0.0.1");

        foreach (var (key, value) in _settings ?? new Dictionary<string, string>())
        {
            builder.UseSetting(key, value);
        }

        // The types of the tests are added by a hosted service that starts before every other one, so that the root
        // loads their files as subjects and not as placeholders that are upgraded later.
        builder.ConfigureServices(services => services.Insert(0, ServiceDescriptor.Singleton<IHostedService>(
            provider => new TestTypeRegistration(this, provider.GetRequiredService<TypeProvider>()))));

        builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(ServerLog));

        // A scan on the Discover page runs the subject discoveries of the application too, which must not search the
        // network of the machine, send broadcasts or bind its ports, or tell the Nuki discovery service its public IP
        // address.
        builder.ConfigureTestServices(services =>
        {
            Replace<ISsdpSearch, EmptySsdpSearch>(services);
            Replace<IMulticastDnsBrowser, EmptyMulticastDnsBrowser>(services);
            Replace<IUdpDiscovery, EmptyUdpDiscovery>(services);
            services.ConfigureHttpClientDefaults(httpClient => httpClient.AddHttpMessageHandler(() => new NukiDiscoveryStub()));
        });
    }

    /// <summary>
    /// Replaces the registration of <typeparamref name="TService"/> with a singleton of
    /// <typeparamref name="TImplementation"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The host does not register <typeparamref name="TService"/>.</exception>
    private static void Replace<TService, TImplementation>(IServiceCollection services)
        where TService : class
        where TImplementation : class, TService
    {
        // A host that stopped registering the service would leave the subject discoveries that need it uncreated in
        // production, while adding it here kept the tests green.
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(TService)))
        {
            throw new InvalidOperationException($"{typeof(TService)} is not registered by the host");
        }

        services.RemoveAll<TService>();
        services.AddSingleton<TService, TImplementation>();
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        // Set CWD to the test output directory so relative paths in test configuration
        // (testRoot.json, ./TestData) resolve correctly regardless of where dotnet test is run from.
        Environment.CurrentDirectory = AppContext.BaseDirectory;

        // The sample packages never change version, and an extracted version folder is reused as is,
        // so a cache left by an earlier run would load the assemblies of a previous plugin build.
        DeletePluginCache();
        ResetTestData();

        return base.CreateHost(builder);
    }

    private static void ResetTestData()
    {
        // Tests write to the copied test data, and the build only copies a file again when its source is newer,
        // so a run that stopped before restoring a file would hand its changes to the next run.
        var sourceDirectory = TestDataSource.DirectoryPath;
        var targetDirectory = Path.Combine(AppContext.BaseDirectory, "TestData");
        foreach (var sourceFile in Directory.EnumerateFiles(sourceDirectory, "*", SearchOption.AllDirectories))
        {
            var targetFile = Path.Combine(targetDirectory, Path.GetRelativePath(sourceDirectory, sourceFile));
            Directory.CreateDirectory(Path.GetDirectoryName(targetFile)!);
            File.Copy(sourceFile, targetFile, overwrite: true);
        }
    }

    private static void DeletePluginCache()
    {
        var cacheDirectory = Path.Combine(AppContext.BaseDirectory, "PluginsCache");
        try
        {
            if (Directory.Exists(cacheDirectory))
            {
                Directory.Delete(cacheDirectory, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"Could not delete the plugin cache '{cacheDirectory}': {exception.Message}");
        }
    }

    private sealed class TestTypeRegistration(WebTestingHostFactory<TProgram> factory, TypeProvider typeProvider) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref factory._startedHostCount);
            typeProvider.AddTypes(factory._testTypes);
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class EmptySsdpSearch : ISsdpSearch
    {
        public Task<IReadOnlyList<SsdpResponse>> SearchAsync(string searchTarget, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<SsdpResponse>>([]);
    }

    private sealed class EmptyMulticastDnsBrowser : IMulticastDnsBrowser
    {
        public Task<IReadOnlyList<MulticastDnsServiceInstance>> BrowseAsync(string serviceType, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<MulticastDnsServiceInstance>>([]);
    }

    private sealed class EmptyUdpDiscovery : IUdpDiscovery
    {
        public IAsyncEnumerable<UdpDatagram> BroadcastAsync(int port, ReadOnlyMemory<byte> request, TimeSpan window, CancellationToken cancellationToken) =>
            AsyncEnumerable.Empty<UdpDatagram>();

        public IAsyncEnumerable<UdpDatagram> ListenAsync(int port, TimeSpan window, CancellationToken cancellationToken) =>
            AsyncEnumerable.Empty<UdpDatagram>();
    }

    /// <summary>
    /// Answers the Nuki discovery service with no bridges and passes every other request on.
    /// </summary>
    private sealed class NukiDiscoveryStub : DelegatingHandler
    {
        private static readonly string DiscoveryHost = new Uri(NukiBridgeDiscovery.DiscoveryAddress).Host;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (string.Equals(request.RequestUri?.Host, DiscoveryHost, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    RequestMessage = request,
                    Content = new StringContent("{\"bridges\":[]}", Encoding.UTF8, "application/json")
                });
            }

            return base.SendAsync(request, cancellationToken);
        }
    }
}
