using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Testing;
using Xunit;

namespace HomeBlaze.OpcUa.Tests;

public class OpcUaServerStartupTests : IAsyncLifetime
{
    private readonly string _configurationPath = Path.Combine(Path.GetTempPath(), $"homeblaze-opcua-root-{Guid.NewGuid():N}.json");
    private readonly StartupGate _gate = new();
    private ServiceProvider? _serviceProvider;
    private RootManager? _rootManager;
    private SubjectPathResolver? _pathResolver;

    public async Task InitializeAsync()
    {
        await File.WriteAllTextAsync(_configurationPath, $$"""{ "$type": "{{typeof(TestRoot).FullName}}" }""");

        var typeProvider = new TypeProvider();
        typeProvider.AddTypes([typeof(TestRoot)]);
        _serviceProvider = new ServiceCollection().BuildServiceProvider();

        var configuration = new Mock<IConfiguration>();
        configuration.Setup(instance => instance["HomeBlaze:RootConfigFile"]).Returns(_configurationPath);

        var context = InterceptorSubjectContext.Create();
        _pathResolver = new SubjectPathResolver(context, () => _rootManager!.Root);
        _rootManager = new RootManager(
            new SubjectTypeRegistry(typeProvider),
            new ConfigurableSubjectSerializer(typeProvider, _serviceProvider),
            context,
            _pathResolver,
            new HomeBlaze.Services.Messaging.EventBus(),
            configuration.Object);

        await _rootManager.StartAsync(CancellationToken.None);
        await _rootManager.RootLoaded.WaitAsync(TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenStartupIsPending_ThenStartWaitsAndReportsIt()
    {
        // Arrange
        var server = CreateServer();

        // Act
        var startTask = server.StartAsync();

        // Assert
        Assert.False(startTask.IsCompleted);
        Assert.Equal(ServiceStatus.Starting, server.Status);
        Assert.Equal("Waiting for startup to complete", server.StatusMessage);

        _gate.CompleteRootLoad();
        await startTask.WaitAsync(TestTimeouts.Default);
        Assert.Equal(ServiceStatus.Error, server.Status);
        Assert.StartsWith("Could not resolve subject", server.StatusMessage);
    }

    [Fact]
    public async Task WhenStoppedWhileWaitingForStartup_ThenTheServerDoesNotStart()
    {
        // Arrange
        var server = CreateServer();
        var startTask = server.StartAsync();

        // Act
        await server.StopAsync();

        // Assert
        await startTask.WaitAsync(TestTimeouts.Default);
        Assert.False(server.IsEnabled);
        Assert.Equal(ServiceStatus.Stopped, server.Status);
        Assert.Null(server.StatusMessage);
    }

    [Fact]
    public async Task WhenStartupTakesLongerThanTheWaitTimeout_ThenTheServerStartsAnywayAndWarns()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider();
        var logger = new RecordingLogger<OpcUaServer>();
        var server = CreateServer(logger, timeProvider);
        var startTask = server.StartAsync();
        timeProvider.Advance(OpcUaServer.StartupWaitTimeout - TimeSpan.FromTicks(1));
        Assert.False(startTask.IsCompleted);

        // Act
        timeProvider.Advance(TimeSpan.FromTicks(1));

        // Assert
        await startTask.WaitAsync(TestTimeouts.Default);
        Assert.False(_gate.Completed.IsCompleted);
        Assert.Equal(ServiceStatus.Error, server.Status);
        Assert.StartsWith("Could not resolve subject", server.StatusMessage);
        var warning = Assert.Single(logger.Warnings);
        Assert.Contains("starts anyway", warning);
        Assert.Contains("/Missing", warning);
    }

    [Fact]
    public async Task WhenStoppedAfterAStartFinishedWaitingForStartup_ThenTheServerDoesNotStart()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider();
        var warningReached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var warningReleased = new TaskCompletionSource();
        var logger = new WarningCallbackLogger<OpcUaServer>(() =>
        {
            warningReached.TrySetResult();
            warningReleased.Task.Wait();
        });
        var server = CreateServer(logger, timeProvider);

        // Started without the test's synchronization context, so the timeout below resumes the start on the
        // dedicated thread, which parks it while it logs the warning, after the wait and before it takes the lock.
        // The start returns once it waits, which is after it created the timer of the timeout.
        var startTask = await DedicatedThreadTestHelpers
            .RunOnDedicatedThreadAsync<Task>(server.StartAsync)
            .WaitAsync(TestTimeouts.Default);
        var timeout = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(
            () => timeProvider.Advance(OpcUaServer.StartupWaitTimeout));
        await warningReached.Task.WaitAsync(TestTimeouts.Default);

        // The hosted start runs ExecuteAsync in the background, and a stop before that skips it, so wait until its
        // own start reports waiting again.
        server.StatusMessage = null;
        await ((IHostedService)server).StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => server.StatusMessage == "Waiting for startup to complete");

        // Act: a hosted stop, as when the subject leaves the tree, which keeps IsEnabled.
        await ((IHostedService)server).StopAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        warningReleased.SetResult();

        // Assert
        await startTask.WaitAsync(TestTimeouts.Default);
        await timeout.WaitAsync(TestTimeouts.Default);
        Assert.True(server.IsEnabled);
        Assert.Equal(ServiceStatus.Stopped, server.Status);
        Assert.Null(server.StatusMessage);
    }

    [Fact]
    public async Task WhenConfigurationIsAppliedBeforeStartupCompleted_ThenItDoesNotWaitAndStartsLater()
    {
        // Arrange
        var server = CreateServer();

        // Act
        await server.ApplyConfigurationAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(_gate.Completed.IsCompleted);
        _gate.CompleteRootLoad();
        await AsyncTestHelpers.WaitUntilAsync(() => server.Status == ServiceStatus.Error);
        Assert.StartsWith("Could not resolve subject", server.StatusMessage);
    }

    // No subject is at /Missing, so a start ends in the status Error, which shows that it ran without opening a port.
    private OpcUaServer CreateServer(ILogger<OpcUaServer>? logger = null, TimeProvider? timeProvider = null)
    {
        var server = new OpcUaServer(_rootManager!, _pathResolver!, logger ?? NullLogger<OpcUaServer>.Instance)
        {
            Name = "Test",
            Path = "/Missing",
            TimeProvider = timeProvider ?? TimeProvider.System
        };

        var context = InterceptorSubjectContext.Create();
        context.AddService(_gate);
        ((IInterceptorSubject)server).Context.AddFallbackContext(context);
        return server;
    }

    public Task DisposeAsync()
    {
        _rootManager?.Dispose();
        _serviceProvider?.Dispose();
        File.Delete(_configurationPath);
        return Task.CompletedTask;
    }
}

[InterceptorSubject]
public partial class TestRoot : IConfigurable
{
    [Configuration]
    public partial string? Name { get; set; }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
