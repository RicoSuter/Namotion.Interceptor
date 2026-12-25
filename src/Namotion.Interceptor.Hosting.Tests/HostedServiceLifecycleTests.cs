using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Hosting.Tests.Models;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;

namespace Namotion.Interceptor.Hosting.Tests;

public class HostedServiceLifecycleTests
{
    private static readonly string[] AllPhases = ["Starting", "Start", "Started", "Stopping", "Stop", "Stopped"];

    [Fact]
    public async Task WhenASubjectStarts_ThenStartingStartAndStartedRunInOrder()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var (host, context, _) = await StartHostAsync();
        using var _ = host;
        var root = CreateRoot(context, recorder);

        // Act
        root.Child = new PersonWithLifecycleService("a", recorder);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => recorder.EntriesOf("a").Count == 3);
        Assert.Equal(["a:Starting", "a:Start", "a:Started"], recorder.EntriesOf("a"));
        await host.StopAsync().WaitAsync(TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenStartingThrows_ThenStartAndStartedDoNotRun()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var (host, context, logger) = await StartHostAsync();
        using var _ = host;
        var root = CreateRoot(context, recorder);

        // Act
        root.Child = new PersonWithLifecycleService("a", recorder) { ThrowInPhase = "Starting" };
        await AsyncTestHelpers.WaitUntilAsync(() => logger.Errors.Count > 0);
        await host.StopAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        var entries = recorder.EntriesOf("a");
        Assert.Equal("a:Starting", entries[0]);
        Assert.DoesNotContain("a:Start", entries);
        Assert.DoesNotContain("a:Started", entries);
        Assert.Equal("Failed to start attached hosted service a.", Assert.Single(logger.Errors));
    }

    [Fact]
    public async Task WhenHostStops_ThenEveryStoppingCompletesBeforeAnyStop()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var (host, context, _) = await StartHostAsync();
        using var _ = host;
        var root = CreateRoot(context, recorder);
        var stoppingGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var a = new PersonWithLifecycleService("a", recorder) { StoppingGate = stoppingGate };
        root.Child = a;
        a.Child = new PersonWithLifecycleService("b", recorder);
        await AsyncTestHelpers.WaitUntilAsync(() =>
            recorder.Entries.Contains("a:Started") && recorder.Entries.Contains("b:Started"));

        // Act
        var stopping = host.StopAsync();
        await AsyncTestHelpers.WaitUntilAsync(() =>
            recorder.Entries.Contains("a:Stopping") && recorder.Entries.Contains("b:Stopping"));
        recorder.Record("test", "GateReleased");
        stoppingGate.SetResult();
        await stopping.WaitAsync(TestTimeouts.Default);

        // Assert
        var entries = recorder.Entries.ToList();
        var gateReleasedIndex = entries.IndexOf("test:GateReleased");
        var stoppingIndexes = IndexesOfPhase(entries, "Stopping");
        var stopIndexes = IndexesOfPhase(entries, "Stop");
        var stoppedIndexes = IndexesOfPhase(entries, "Stopped");
        Assert.Equal(3, stoppingIndexes.Length);
        Assert.Equal(3, stopIndexes.Length);
        Assert.Equal(3, stoppedIndexes.Length);
        Assert.True(stopIndexes.Min() > gateReleasedIndex, string.Join(", ", entries));
        Assert.True(stopIndexes.Min() > stoppingIndexes.Max(), string.Join(", ", entries));
        Assert.True(stoppedIndexes.Min() > stopIndexes.Max(), string.Join(", ", entries));
    }

    [Fact]
    public async Task WhenStoppingThrowsOnHostStop_ThenStopAndStoppedStillRun()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var (host, context, logger) = await StartHostAsync();
        using var _ = host;
        var root = CreateRoot(context, recorder);
        var a = new PersonWithLifecycleService("a", recorder) { ThrowInPhase = "Stopping" };
        root.Child = a;
        a.Child = new PersonWithLifecycleService("b", recorder);
        await AsyncTestHelpers.WaitUntilAsync(() =>
            recorder.Entries.Contains("a:Started") && recorder.Entries.Contains("b:Started"));

        // Act
        await host.StopAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(AllPhases.Select(phase => "a:" + phase), recorder.EntriesOf("a"));
        Assert.Equal(AllPhases.Select(phase => "b:" + phase), recorder.EntriesOf("b"));
        Assert.Equal("Failed to run StoppingAsync of hosted service a.", Assert.Single(logger.Errors));
    }

    [Fact]
    public async Task WhenTheStopTokenIsCanceledDuringStopping_ThenStopAndStoppedStillRun()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var (host, context, _) = await StartHostAsync();
        using var _ = host;
        var root = CreateRoot(context, recorder);
        var stoppingGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        root.Child = new PersonWithLifecycleService("a", recorder) { StoppingGate = stoppingGate };
        await AsyncTestHelpers.WaitUntilAsync(() => recorder.Entries.Contains("a:Started"));
        using var cancellation = new CancellationTokenSource();

        // Act
        var stopping = host.StopAsync(cancellation.Token);
        await AsyncTestHelpers.WaitUntilAsync(() => recorder.Entries.Contains("a:Stopping"));
        await cancellation.CancelAsync();
        await stopping.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(AllPhases.Select(phase => "a:" + phase), recorder.EntriesOf("a"));
    }

    [Fact]
    public async Task WhenStoppingIgnoresTheToken_ThenStopAndStoppedStillRun()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var (host, context, _) = await StartHostAsync();
        using var _ = host;
        var root = CreateRoot(context, recorder);
        var stoppingGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        root.Child = new PersonWithLifecycleService("a", recorder)
        {
            StoppingGate = stoppingGate,
            StoppingIgnoresToken = true
        };
        await AsyncTestHelpers.WaitUntilAsync(() => recorder.Entries.Contains("a:Started"));
        using var cancellation = new CancellationTokenSource();

        try
        {
            // Act
            var stopping = host.StopAsync(cancellation.Token);
            await AsyncTestHelpers.WaitUntilAsync(() => recorder.Entries.Contains("a:Stopping"));
            await cancellation.CancelAsync();
            await stopping.WaitAsync(TestTimeouts.Default);

            // Assert
            Assert.Equal(AllPhases.Select(phase => "a:" + phase), recorder.EntriesOf("a"));
        }
        finally
        {
            stoppingGate.TrySetResult();
        }
    }

    [Fact]
    public async Task WhenAnAbandonedStoppingFaultsLater_ThenTheFaultIsLogged()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var (host, context, logger) = await StartHostAsync();
        using var _ = host;
        var root = CreateRoot(context, recorder);
        var stoppingGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        root.Child = new PersonWithLifecycleService("a", recorder)
        {
            StoppingGate = stoppingGate,
            StoppingIgnoresToken = true,
            ThrowInPhase = "Stopping"
        };
        await AsyncTestHelpers.WaitUntilAsync(() => recorder.Entries.Contains("a:Started"));
        using var cancellation = new CancellationTokenSource();
        var stopping = host.StopAsync(cancellation.Token);
        await AsyncTestHelpers.WaitUntilAsync(() => recorder.Entries.Contains("a:Stopping"));
        await cancellation.CancelAsync();
        await stopping.WaitAsync(TestTimeouts.Default);
        Assert.Empty(logger.Errors);

        // Act
        stoppingGate.SetResult();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => logger.Errors.Count > 0);
        Assert.Equal("Failed to run StoppingAsync of hosted service a.", Assert.Single(logger.Errors));
    }

    [Fact]
    public async Task WhenASubjectLeavesTheGraph_ThenStoppingStopAndStoppedRunInOrder()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var (host, context, _) = await StartHostAsync();
        using var _ = host;
        var root = CreateRoot(context, recorder);
        root.Child = new PersonWithLifecycleService("a", recorder);
        await AsyncTestHelpers.WaitUntilAsync(() => recorder.Entries.Contains("a:Started"));

        // Act
        root.Child = null;

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => recorder.Entries.Contains("a:Stopped"));
        Assert.Equal(AllPhases.Select(phase => "a:" + phase), recorder.EntriesOf("a"));
        await host.StopAsync().WaitAsync(TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenStoppingThrowsOnLeave_ThenStopAndStoppedStillRun()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var (host, context, logger) = await StartHostAsync();
        using var _ = host;
        var root = CreateRoot(context, recorder);
        root.Child = new PersonWithLifecycleService("a", recorder) { ThrowInPhase = "Stopping" };
        await AsyncTestHelpers.WaitUntilAsync(() => recorder.Entries.Contains("a:Started"));

        // Act
        root.Child = null;

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => logger.Errors.Count > 0);
        Assert.Equal(AllPhases.Select(phase => "a:" + phase), recorder.EntriesOf("a"));
        Assert.Equal("Failed to stop detached hosted service a.", Assert.Single(logger.Errors));
        await host.StopAsync().WaitAsync(TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenASubjectIsAddedDuringStopping_ThenItIsNotStarted()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var (host, context, _) = await StartHostAsync();
        using var _ = host;
        var root = CreateRoot(context, recorder);
        var stoppingGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var a = new PersonWithLifecycleService("a", recorder) { StoppingGate = stoppingGate };
        root.Child = a;
        await AsyncTestHelpers.WaitUntilAsync(() => recorder.Entries.Contains("a:Started"));

        // Act
        var stopping = host.StopAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => recorder.Entries.Contains("a:Stopping"));
        a.Child = new PersonWithLifecycleService("b", recorder);
        stoppingGate.SetResult();
        await stopping.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Empty(recorder.EntriesOf("b"));
    }

    [Fact]
    public async Task WhenHostStopsWhileAStartIsDeferred_ThenTheServiceNeverStarts()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var (host, context, _) = await StartHostAsync();
        using var _ = host;
        var root = CreateRoot(context, recorder);
        var stoppingGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var a = new PersonWithLifecycleService("a", recorder) { StoppingGate = stoppingGate };
        root.Child = a;
        await AsyncTestHelpers.WaitUntilAsync(() => recorder.Entries.Contains("a:Started"));

        // Registered after the earlier starts, so its deferral is the one of "b" alone.
        var startOfB = new StartupCompletionProbe();
        context.AddService<IStartupCompletion>(startOfB);
        var deferral = context.DeferHostedServiceStarts()!;
        a.Child = new PersonWithLifecycleService("b", recorder);

        // Act
        var stopping = host.StopAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => recorder.Entries.Contains("a:Stopping"));
        deferral.Dispose();
        await startOfB.Released.Task.WaitAsync(TestTimeouts.Default);
        stoppingGate.SetResult();
        await stopping.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(["b:Stopping", "b:Stop", "b:Stopped"], recorder.EntriesOf("b"));
    }

    [Fact]
    public async Task WhenAStartIsSlow_ThenTheOtherServicesStoppingRunsWithoutWaiting()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var (host, context, _) = await StartHostAsync();
        using var _ = host;
        var root = CreateRoot(context, recorder);
        var b = new PersonWithLifecycleService("b", recorder);
        root.Child = b;
        await AsyncTestHelpers.WaitUntilAsync(() => recorder.Entries.Contains("b:Started"));
        var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        b.Child = new PersonWithLifecycleService("a", recorder) { StartGate = startGate, StartIgnoresToken = true };
        await AsyncTestHelpers.WaitUntilAsync(() => recorder.Entries.Contains("a:Start"));

        // Act
        var stopping = host.StopAsync();
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(() => recorder.Entries.Contains("b:Stopping"));
            recorder.Record("test", "StartReleased");
        }
        finally
        {
            startGate.TrySetResult();
        }
        await stopping.WaitAsync(TestTimeouts.Default);

        // Assert
        var entries = recorder.Entries.ToList();
        var startReleasedIndex = entries.IndexOf("test:StartReleased");
        var aStoppingIndex = entries.IndexOf("a:Stopping");
        Assert.Equal(AllPhases.Select(phase => "a:" + phase), recorder.EntriesOf("a"));
        Assert.True(entries.IndexOf("b:Stopping") < startReleasedIndex, string.Join(", ", entries));
        Assert.True(entries.IndexOf("a:Started") > startReleasedIndex, string.Join(", ", entries));
        Assert.True(IndexesOfPhase(entries, "Stop").Min() > aStoppingIndex, string.Join(", ", entries));
    }

    [Fact]
    public async Task WhenAStartBlocksUntilCanceled_ThenShutdownDoesNotWaitForTheStopTimeout()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var (host, context, logger) = await StartHostAsync();
        using var _ = host;
        var root = CreateRoot(context, recorder);
        var b = new PersonWithLifecycleService("b", recorder);
        root.Child = b;
        await AsyncTestHelpers.WaitUntilAsync(() => recorder.Entries.Contains("b:Started"));
        var neverOpened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        b.Child = new PersonWithLifecycleService("a", recorder) { StartGate = neverOpened };
        await AsyncTestHelpers.WaitUntilAsync(() => recorder.Entries.Contains("a:Start"));

        // Act
        await host.StopAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(b.StopTokenWasCanceled);
        Assert.Equal(["a:Starting", "a:Start", "a:Stopping", "a:Stop", "a:Stopped"], recorder.EntriesOf("a"));
        Assert.Empty(logger.Errors);
    }

    [Fact]
    public async Task WhenTheHostIsStoppedTwice_ThenEveryHookRunsOnce()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var (host, context, _) = await StartHostAsync();
        using var _ = host;
        var root = CreateRoot(context, recorder);
        root.Child = new PersonWithLifecycleService("a", recorder);
        await AsyncTestHelpers.WaitUntilAsync(() => recorder.Entries.Contains("a:Started"));

        // Act
        await host.StopAsync().WaitAsync(TestTimeouts.Default);
        await host.StopAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(AllPhases.Select(phase => "root:" + phase), recorder.EntriesOf("root"));
        Assert.Equal(AllPhases.Select(phase => "a:" + phase), recorder.EntriesOf("a"));
    }

    [Fact]
    public async Task WhenAnAttachedServiceIsDetached_ThenStoppingStopAndStoppedRunInOrder()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var (host, context, _) = await StartHostAsync();
        using var _ = host;
        var person = new Person(context);
        var service = new RecordingLifecycleService("a", recorder);
        await person.AttachHostedServiceAsync(service, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Act
        await person.DetachHostedServiceAsync(service, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(AllPhases.Select(phase => "a:" + phase), recorder.EntriesOf("a"));
        await host.StopAsync().WaitAsync(TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenAnAttachedServicesStartingThrows_ThenAttachHostedServiceAsyncThrows()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var (host, context, logger) = await StartHostAsync();
        using var _ = host;
        var person = new Person(context);
        var service = new RecordingLifecycleService("a", recorder) { ThrowInPhase = "Starting" };

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => person.AttachHostedServiceAsync(service, CancellationToken.None).WaitAsync(TestTimeouts.Default));
        Assert.Equal(["a:Starting"], recorder.EntriesOf("a"));
        Assert.Empty(logger.Errors);
        await host.StopAsync().WaitAsync(TestTimeouts.Default);
    }

    private static async Task<(IHost Host, IInterceptorSubjectContext Context, RecordingLogger Logger)> StartHostAsync()
    {
        var builder = Host.CreateApplicationBuilder();
        var logger = new RecordingLogger();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(new RecordingLoggerProvider(logger));

        var context = InterceptorSubjectContext
            .Create()
            .WithContextInheritance()
            .WithHostedServices(builder.Services);

        var host = builder.Build();
        await host.StartAsync().WaitAsync(TestTimeouts.Default);
        return (host, context, logger);
    }

    /// <summary>
    /// Creates the subject that holds the children. It records as "root" and is itself started and stopped.
    /// </summary>
    private static PersonWithLifecycleService CreateRoot(IInterceptorSubjectContext context, LifecycleRecorder recorder)
    {
        var root = new PersonWithLifecycleService("root", recorder);
        ((IInterceptorSubject)root).Context.AddFallbackContext(context);
        return root;
    }

    private static int[] IndexesOfPhase(IReadOnlyList<string> entries, string phase)
    {
        return Enumerable.Range(0, entries.Count)
            .Where(index => entries[index].EndsWith(":" + phase, StringComparison.Ordinal))
            .ToArray();
    }

    /// <summary>
    /// Signals once the start that deferred startup completion has run, or was canceled.
    /// </summary>
    private sealed class StartupCompletionProbe : IStartupCompletion, IDisposable
    {
        public TaskCompletionSource Released { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IDisposable Defer() => this;

        public void Dispose() => Released.TrySetResult();
    }
}
