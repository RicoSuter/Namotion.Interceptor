using Microsoft.Extensions.Hosting;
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
        var (host, context) = await StartHostAsync();
        using var _ = host;
        var root = CreateRoot(context, recorder);

        // Act
        root.Child = new PersonWithLifecycleService("a", recorder);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => recorder.EntriesOf("a").Count == 3);
        Assert.Equal(["a:Starting", "a:Start", "a:Started"], recorder.EntriesOf("a"));
        await host.StopAsync();
    }

    [Fact]
    public async Task WhenStartingThrows_ThenStartAndStartedDoNotRun()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var (host, context) = await StartHostAsync();
        using var _ = host;
        var root = CreateRoot(context, recorder);

        // Act
        var a = new PersonWithLifecycleService("a", recorder) { ThrowInPhase = "Starting" };
        root.Child = a;
        a.Child = new PersonWithLifecycleService("z", recorder);

        // Assert
        // The action loop runs starts one at a time, so the start of "a" is done once "z" has started.
        await AsyncTestHelpers.WaitUntilAsync(() => recorder.Entries.Contains("z:Started"));
        Assert.Equal(["a:Starting"], recorder.EntriesOf("a"));
        await host.StopAsync();
    }

    [Fact]
    public async Task WhenHostStops_ThenEveryStoppingCompletesBeforeAnyStop()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var (host, context) = await StartHostAsync();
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
        Assert.DoesNotContain(recorder.Entries, entry => entry.EndsWith(":Stop", StringComparison.Ordinal));
        stoppingGate.SetResult();
        await stopping;

        // Assert
        var entries = recorder.Entries;
        var stoppingIndexes = IndexesOfPhase(entries, "Stopping");
        var stopIndexes = IndexesOfPhase(entries, "Stop");
        var stoppedIndexes = IndexesOfPhase(entries, "Stopped");
        Assert.Equal(3, stoppingIndexes.Length);
        Assert.Equal(3, stopIndexes.Length);
        Assert.Equal(3, stoppedIndexes.Length);
        Assert.True(stopIndexes.Min() > stoppingIndexes.Max(), string.Join(", ", entries));
        Assert.True(stoppedIndexes.Min() > stopIndexes.Max(), string.Join(", ", entries));
    }

    [Fact]
    public async Task WhenStoppingThrowsOnHostStop_ThenStopAndStoppedStillRun()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var (host, context) = await StartHostAsync();
        using var _ = host;
        var root = CreateRoot(context, recorder);
        root.Child = new PersonWithLifecycleService("a", recorder) { ThrowInPhase = "Stopping" };
        await AsyncTestHelpers.WaitUntilAsync(() => recorder.Entries.Contains("a:Started"));

        // Act
        await host.StopAsync();

        // Assert
        Assert.Equal(AllPhases.Select(phase => "a:" + phase), recorder.EntriesOf("a"));
    }

    [Fact]
    public async Task WhenTheStopTokenIsCanceledDuringStopping_ThenStopAndStoppedStillRun()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var (host, context) = await StartHostAsync();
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
        await stopping;

        // Assert
        Assert.Equal(AllPhases.Select(phase => "a:" + phase), recorder.EntriesOf("a"));
    }

    [Fact]
    public async Task WhenStoppingIgnoresTheToken_ThenStopAndStoppedStillRun()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var (host, context) = await StartHostAsync();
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
            await stopping;

            // Assert
            Assert.Equal(AllPhases.Select(phase => "a:" + phase), recorder.EntriesOf("a"));
        }
        finally
        {
            stoppingGate.TrySetResult();
        }
    }

    [Fact]
    public async Task WhenASubjectLeavesTheGraph_ThenStoppingStopAndStoppedRunInOrder()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var (host, context) = await StartHostAsync();
        using var _ = host;
        var root = CreateRoot(context, recorder);
        root.Child = new PersonWithLifecycleService("a", recorder);
        await AsyncTestHelpers.WaitUntilAsync(() => recorder.Entries.Contains("a:Started"));

        // Act
        root.Child = null;

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => recorder.Entries.Contains("a:Stopped"));
        Assert.Equal(AllPhases.Select(phase => "a:" + phase), recorder.EntriesOf("a"));
        await host.StopAsync();
    }

    [Fact]
    public async Task WhenStoppingThrowsOnLeave_ThenStopAndStoppedStillRun()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var (host, context) = await StartHostAsync();
        using var _ = host;
        var root = CreateRoot(context, recorder);
        root.Child = new PersonWithLifecycleService("a", recorder) { ThrowInPhase = "Stopping" };
        await AsyncTestHelpers.WaitUntilAsync(() => recorder.Entries.Contains("a:Started"));

        // Act
        root.Child = null;

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => recorder.Entries.Contains("a:Stopped"));
        Assert.Equal(AllPhases.Select(phase => "a:" + phase), recorder.EntriesOf("a"));
        await host.StopAsync();
    }

    [Fact]
    public async Task WhenASubjectIsAddedDuringStopping_ThenItIsNotStarted()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var (host, context) = await StartHostAsync();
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
        await stopping;

        // Assert
        Assert.Empty(recorder.EntriesOf("b"));
    }

    [Fact]
    public async Task WhenHostStopsWhileAStartIsDeferred_ThenTheServiceNeverStarts()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var (host, context) = await StartHostAsync();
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
        await stopping;

        // Assert
        Assert.Equal(["b:Stopping", "b:Stop", "b:Stopped"], recorder.EntriesOf("b"));
    }

    [Fact]
    public async Task WhenAStartIsSlow_ThenTheOtherServicesStoppingRunsWithoutWaiting()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var (host, context) = await StartHostAsync();
        using var _ = host;
        var root = CreateRoot(context, recorder);
        var b = new PersonWithLifecycleService("b", recorder);
        root.Child = b;
        await AsyncTestHelpers.WaitUntilAsync(() => recorder.Entries.Contains("b:Started"));
        var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        b.Child = new PersonWithLifecycleService("a", recorder) { StartGate = startGate };
        await AsyncTestHelpers.WaitUntilAsync(() => recorder.Entries.Contains("a:Start"));

        // Act
        var stopping = host.StopAsync();
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(() => recorder.Entries.Contains("b:Stopping"));

            // Assert
            Assert.Equal(["a:Starting", "a:Start"], recorder.EntriesOf("a"));
        }
        finally
        {
            startGate.TrySetResult();
        }
        await stopping;
        Assert.Equal(AllPhases.Select(phase => "a:" + phase), recorder.EntriesOf("a"));
    }

    [Fact]
    public async Task WhenAnAttachedServiceIsDetached_ThenStoppingStopAndStoppedRunInOrder()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var (host, context) = await StartHostAsync();
        using var _ = host;
        var person = new Person(context);
        var service = new RecordingLifecycleService("a", recorder);
        await person.AttachHostedServiceAsync(service, CancellationToken.None);

        // Act
        await person.DetachHostedServiceAsync(service, CancellationToken.None);

        // Assert
        Assert.Equal(AllPhases.Select(phase => "a:" + phase), recorder.EntriesOf("a"));
        await host.StopAsync();
    }

    [Fact]
    public async Task WhenAnAttachedServicesStartingThrows_ThenAttachHostedServiceAsyncThrows()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var (host, context) = await StartHostAsync();
        using var _ = host;
        var person = new Person(context);
        var service = new RecordingLifecycleService("a", recorder) { ThrowInPhase = "Starting" };

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => person.AttachHostedServiceAsync(service, CancellationToken.None));
        Assert.Equal(["a:Starting"], recorder.EntriesOf("a"));
        await host.StopAsync();
    }

    private static async Task<(IHost Host, IInterceptorSubjectContext Context)> StartHostAsync()
    {
        var builder = Host.CreateApplicationBuilder();

        var context = InterceptorSubjectContext
            .Create()
            .WithContextInheritance()
            .WithHostedServices(builder.Services);

        var host = builder.Build();
        await host.StartAsync();
        return (host, context);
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
