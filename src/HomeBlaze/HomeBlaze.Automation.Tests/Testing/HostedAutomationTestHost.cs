using HomeBlaze.Automation.Runtime;
using HomeBlaze.Services.DataDirectories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Hosting;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Automation.Tests.Testing;

/// <summary>
/// Automations that the hosted service handler of their context starts when they are attached and stops when they are
/// detached, next to a sensor at <c>/Weather</c> and blinds at <c>/Blinds</c>, with the subject data folders of the
/// application: the graph is settled at once, a new id is saved by <see cref="Writer"/>, and a folder has
/// one owner at a time, which another instance gets only once the owner is detached and its hosted services stopped.
/// </summary>
internal sealed class HostedAutomationTestHost : IAsyncDisposable
{
    private readonly ServiceProvider _services;
    private readonly IHostedService[] _hostedServices;
    private readonly SubjectDataDirectories _dataDirectories;

    private HostedAutomationTestHost(
        TestGraph graph,
        FakeTimeProvider time,
        string dataDirectory,
        RecordingConfigurationWriter writer,
        ServiceProvider services,
        SubjectDataDirectories dataDirectories)
    {
        Graph = graph;
        Writer = writer;
        Clock = new TestClock(time);
        DataDirectory = dataDirectory;
        _services = services;
        _hostedServices = [.. services.GetServices<IHostedService>()];
        _dataDirectories = dataDirectories;
    }

    public TestGraph Graph { get; }

    public TestClock Clock { get; }

    public string DataDirectory { get; }

    /// <summary>The writer that saves the configuration of every subject, which accepts every write.</summary>
    public RecordingConfigurationWriter Writer { get; }

    public MessageLogger Logger { get; } = new();

    public TestSensor Weather { get; } = new();

    public TestBlinds Blinds { get; } = new();

    public static async Task<HostedAutomationTestHost> StartAsync()
    {
        var time = new FakeTimeProvider(AutomationTestHost.Start);
        time.SetLocalTimeZone(TimeZoneInfo.Utc);
        var serviceCollection = new ServiceCollection()
            .AddSingleton<AutomationChangeDispatcher>()
            .AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        var graph = new TestGraph();
        graph.Context.WithHostedServices(serviceCollection);
        var dataDirectory = Directory.CreateTempSubdirectory("automation-test").FullName;
        var writer = new RecordingConfigurationWriter();
        var dataDirectories = new SubjectDataDirectories(
            dataDirectory,
            _ => Task.FromResult<IInterceptorSubject>(graph.Root),
            _ => writer,
            (subject, cancellationToken) => subject.WaitForHostedServicesStoppedAsync(cancellationToken),
            time,
            NullLogger<SubjectDataDirectories>.Instance);
        graph.Context.AddService(dataDirectories);

        var host = new HostedAutomationTestHost(graph, time, dataDirectory, writer, serviceCollection.BuildServiceProvider(), dataDirectories);
        foreach (var hostedService in host._hostedServices)
        {
            await hostedService.StartAsync(CancellationToken.None);
        }

        graph.Add("Weather", host.Weather);
        graph.Add("Blinds", host.Blinds);
        return host;
    }

    /// <summary>Creates an automation with the services of the host, not attached yet.</summary>
    public Automation CreateAutomation(string name, Action<Automation> configure)
    {
        var automation = new Automation(Graph.Resolver, Clock, new AllowAllAutomationAuthorizer(), _services, Logger) { Name = name };
        configure(automation);
        return automation;
    }

    /// <summary>Attaches a new automation under <c>/key</c> and waits until it runs its rules.</summary>
    public async Task<Automation> AddAutomationAsync(string key, Action<Automation> configure)
    {
        var automation = CreateAutomation(key, configure);
        Graph.Add(key, automation);
        await WaitUntilRunningAsync(automation);
        return automation;
    }

    /// <summary>The checkpoint file in the data folder of the automation.</summary>
    public string GetCheckpointPath(Automation automation) =>
        Path.Combine(DataDirectory, "Subjects", automation.DataDirectoryId!, "checkpoint.json");

    /// <summary>
    /// Waits until the hosted service handler started the automation and its worker runs its rules, which it does once it
    /// got its data folder and restored its checkpoint, and then until it processed what was queued meanwhile.
    /// </summary>
    public static async Task WaitUntilRunningAsync(Automation automation)
    {
        await AsyncTestHelpers.WaitUntilAsync(() => automation.IsRunningRules);
        await automation.FlushAsync();
    }

    public async ValueTask DisposeAsync()
    {
        Blinds.EndStall();
        foreach (var hostedService in _hostedServices.Reverse())
        {
            await hostedService.StopAsync(CancellationToken.None);
        }

        _dataDirectories.Stop();
        await _services.DisposeAsync();
        Directory.Delete(DataDirectory, recursive: true);
    }
}
