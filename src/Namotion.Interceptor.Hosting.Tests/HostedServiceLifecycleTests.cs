using Microsoft.Extensions.DependencyInjection;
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
        var (host, _, recorder, root, _) = await StartHostAsync();
        using var _ = host;

        // Act
        root.Child = new PersonWithLifecycleService("a", recorder);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => recorder.EntriesOf("a").Length == 3);
        Assert.Equal(["a:Starting", "a:Start", "a:Started"], recorder.EntriesOf("a"));
        await host.StopAsync().WaitAsync(TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenStartingThrows_ThenStartAndStartedDoNotRunButTheStopHooksDo()
    {
        // Arrange
        var (host, _, recorder, root, logger) = await StartHostAsync();
        using var _ = host;

        // Act
        root.Child = new PersonWithLifecycleService("a", recorder) { ThrowInPhase = "Starting" };
        await AsyncTestHelpers.WaitUntilAsync(() => logger.Errors.Count > 0);
        await host.StopAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(["a:Starting", "a:Stopping", "a:Stop", "a:Stopped"], recorder.EntriesOf("a"));
        Assert.Equal("Failed to start hosted service for subject a.", Assert.Single(logger.Errors));
    }

    [Fact]
    public async Task WhenHostStops_ThenEveryStoppingCompletesBeforeAnyStop()
    {
        // Arrange
        var (host, _, recorder, root, _) = await StartHostAsync();
        using var _ = host;
        var stoppingGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var a = new PersonWithLifecycleService("a", recorder) { StoppingGate = stoppingGate };
        var b = new PersonWithLifecycleService("b", recorder);
        root.Child = a;
        a.Child = b;
        await recorder.WaitForAsync("a:Started", "b:Started");

        // Act
        var stopping = host.StopAsync();
        await recorder.WaitForAsync("a:Stopping", "b:Stopping");
        // "a" is held in its StoppingAsync by the gate.
        recorder.Record("test", "GateReleased");
        stoppingGate.SetResult();
        await stopping.WaitAsync(TestTimeouts.Default);

        // Assert
        AssertStopPhasesInOrderAfterGateRelease(recorder.Entries, serviceCount: 3);
    }

    [Fact]
    public async Task WhenTheHostIsStoppedConcurrently_ThenTheSecondStopWaitsForTheFirst()
    {
        // Arrange
        var (host, _, recorder, root, _) = await StartHostAsync();
        using var _ = host;
        var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
        var stoppingGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        root.Child = new PersonWithLifecycleService("a", recorder) { StoppingGate = stoppingGate };
        await recorder.WaitForAsync("a:Started");
        var firstStop = host.StopAsync();
        await recorder.WaitForAsync("a:Stopping");

        // Act
        var secondStop = host.StopAsync();
        // The host fires ApplicationStopping right after the handler's StoppingAsync returns.
        var secondStopPassedStopping = lifetime.ApplicationStopping.IsCancellationRequested;
        recorder.Record("test", "GateReleased");
        stoppingGate.SetResult();
        await Task.WhenAll(firstStop, secondStop).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(secondStopPassedStopping);
        AssertStopPhasesInOrderAfterGateRelease(recorder.Entries, serviceCount: 2);
        Assert.Equal(AllPhasesOf("root"), recorder.EntriesOf("root"));
        Assert.Equal(AllPhasesOf("a"), recorder.EntriesOf("a"));
    }

    [Fact]
    public async Task WhenStoppingThrowsOnHostStop_ThenStopAndStoppedStillRun()
    {
        // Arrange
        var (host, _, recorder, root, logger) = await StartHostAsync();
        using var _ = host;
        var a = new PersonWithLifecycleService("a", recorder) { ThrowInPhase = "Stopping" };
        root.Child = a;
        a.Child = new PersonWithLifecycleService("b", recorder);
        await recorder.WaitForAsync("a:Started", "b:Started");

        // Act
        await host.StopAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(AllPhasesOf("a"), recorder.EntriesOf("a"));
        Assert.Equal(AllPhasesOf("b"), recorder.EntriesOf("b"));
        Assert.Equal("Failed to run StoppingAsync of hosted service a.", Assert.Single(logger.Errors));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTheStopTokenIsCanceledDuringStopping_ThenStopAndStoppedStillRun(bool stoppingIgnoresToken)
    {
        // Arrange
        var (host, _, recorder, root, _) = await StartHostAsync();
        using var _ = host;
        var stoppingGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        root.Child = new PersonWithLifecycleService("a", recorder)
        {
            StoppingGate = stoppingGate,
            StoppingIgnoresToken = stoppingIgnoresToken
        };
        await recorder.WaitForAsync("a:Started");

        try
        {
            // Act
            await StopWithTokenCanceledDuringStoppingAsync(host, recorder);

            // Assert - past the canceled token the shutdown no longer waits for StoppedAsync, which still runs.
            await recorder.WaitForAsync("a:Stopped");
            Assert.Equal(AllPhasesOf("a"), recorder.EntriesOf("a"));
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
        var (host, _, recorder, root, logger) = await StartHostAsync();
        using var _ = host;
        var stoppingGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        root.Child = new PersonWithLifecycleService("a", recorder)
        {
            StoppingGate = stoppingGate,
            StoppingIgnoresToken = true,
            ThrowInPhase = "Stopping"
        };
        await recorder.WaitForAsync("a:Started");
        await StopWithTokenCanceledDuringStoppingAsync(host, recorder);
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
        var (host, _, recorder, root, _) = await StartHostAsync();
        using var _ = host;
        root.Child = new PersonWithLifecycleService("a", recorder);
        await recorder.WaitForAsync("a:Started");

        // Act
        root.Child = null;

        // Assert
        await recorder.WaitForAsync("a:Stopped");
        Assert.Equal(AllPhasesOf("a"), recorder.EntriesOf("a"));
        await host.StopAsync().WaitAsync(TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenStoppingThrowsOnLeave_ThenStopAndStoppedStillRun()
    {
        // Arrange
        var (host, _, recorder, root, logger) = await StartHostAsync();
        using var _ = host;
        root.Child = new PersonWithLifecycleService("a", recorder) { ThrowInPhase = "Stopping" };
        await recorder.WaitForAsync("a:Started");

        // Act
        root.Child = null;

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => logger.Errors.Count > 0);
        Assert.Equal(AllPhasesOf("a"), recorder.EntriesOf("a"));
        Assert.Equal("Failed to stop hosted service for subject a.", Assert.Single(logger.Errors));
        await host.StopAsync().WaitAsync(TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenASubjectLeavesTheGraphDuringStopping_ThenEveryHookRunsOnce()
    {
        // Arrange
        var (host, _, recorder, root, _) = await StartHostAsync();
        using var _ = host;
        var stoppingGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var a = new PersonWithLifecycleService("a", recorder) { StoppingGate = stoppingGate };
        var b = new PersonWithLifecycleService("b", recorder);
        root.Child = a;
        a.Child = b;
        await recorder.WaitForAsync("a:Started", "b:Started");

        // Act - "b" leaves while "a" holds the stopping phase, after that phase called the StoppingAsync of "b".
        var stopping = host.StopAsync();
        await recorder.WaitForAsync("a:Stopping", "b:Stopping");
        a.Child = null;
        await recorder.WaitForAsync("b:Stopped");
        stoppingGate.SetResult();
        await stopping.WaitAsync(TestTimeouts.Default);

        // Assert - stopped at once, as at run time, and released, so another host it joined could take it over.
        Assert.Equal(AllPhasesOf("b"), recorder.EntriesOf("b"));
        Assert.Equal(AllPhasesOf("a"), recorder.EntriesOf("a"));
    }

    [Fact]
    public async Task WhenASubjectIsAddedDuringStopping_ThenItIsNotStarted()
    {
        // Arrange
        var (host, _, recorder, root, _) = await StartHostAsync();
        using var _ = host;
        var stoppingGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var a = new PersonWithLifecycleService("a", recorder) { StoppingGate = stoppingGate };
        root.Child = a;
        await recorder.WaitForAsync("a:Started");

        // Act
        var stopping = host.StopAsync();
        await recorder.WaitForAsync("a:Stopping");
        a.Child = new PersonWithLifecycleService("b", recorder);
        stoppingGate.SetResult();
        await stopping.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Empty(recorder.EntriesOf("b"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAServiceAttachesOrDetachesDuringStopping_ThenTheRefusedCallCompletesCanceledWithItsStoppingToken(bool detach)
    {
        // Arrange
        var (host, context, recorder, root, logger) = await StartHostAsync();
        using var _ = host;
        var stoppingGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        root.Child = new PersonWithLifecycleService("a", recorder) { StoppingGate = stoppingGate };
        var caller = new CallingBackgroundService(new RecordingLifecycleService("c", recorder), detach, recorder);
        ((IInterceptorSubject)caller).Context.AddFallbackContext(context);
        await recorder.WaitForAsync("a:Started", "caller:Ready");

        // Act
        var stopping = host.StopAsync();
        await recorder.WaitForAsync("a:Stopping");
        caller.CallGate.SetResult();
        await recorder.WaitForAsync("caller:Called");
        recorder.Record("test", "GateReleased");
        stoppingGate.SetResult();
        await stopping.WaitAsync(TestTimeouts.Default);

        // Assert
        var entries = recorder.Entries;
        string[] expectedEntriesOfC = detach ? [.. AllPhasesOf("c")] : [];
        Assert.Equal(["caller:Ready", "caller:Called", "caller:Canceled"], recorder.EntriesOf("caller"));
        Assert.True(entries.IndexOf("caller:Canceled") > entries.IndexOf("test:GateReleased"), string.Join(", ", entries));
        Assert.Equal(expectedEntriesOfC, recorder.EntriesOf("c"));
        Assert.Empty(logger.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAServiceTheHostStopsFirstDetachesWithAnUncancelableTokenOrTheStopToken_ThenTheHostStopDoesNotWaitForTheStopToken(bool passStopToken)
    {
        // Arrange
        Person? person = null;
        RecordingLifecycleService? service = null;
        DetachingHostedService? detaching = null;
        var (host, _, recorder, _, _) = await StartHostAsync((services, context, serviceRecorder) =>
        {
            person = new Person(context);
            service = new RecordingLifecycleService("a", serviceRecorder);
            detaching = new DetachingHostedService(person, stopToken => passStopToken ? stopToken : CancellationToken.None);
            // Registered after the handler, so the host stops it before the handler.
            services.AddHostedService(_ => detaching);
        });
        using var _ = host;
        detaching!.Attachment = await person!.AttachHostedServiceAsync(() => service!, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Act
        await host.StopAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(AllPhasesOf("a"), recorder.EntriesOf("a"));
        Assert.False(service!.StopTokenWasCanceled);
    }

    [Fact]
    public async Task WhenAServiceTheHostStopsFirstDetachesWithAnUnrelatedToken_ThenTheHostStopTokenEndsTheWait()
    {
        // Arrange
        using var unrelated = new CancellationTokenSource();
        Person? person = null;
        RecordingLifecycleService? service = null;
        DetachingHostedService? detaching = null;
        var (host, _, recorder, _, _) = await StartHostAsync((services, context, serviceRecorder) =>
        {
            person = new Person(context);
            service = new RecordingLifecycleService("a", serviceRecorder);
            detaching = new DetachingHostedService(person, _ => unrelated.Token);
            // Registered after the handler, so the host stops it before the handler.
            services.AddHostedService(_ => detaching);
        });
        using var _ = host;
        detaching!.Attachment = await person!.AttachHostedServiceAsync(() => service!, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        using var stop = new CancellationTokenSource();

        // Act
        var stopping = host.StopAsync(stop.Token);
        await detaching!.DetachCalled.Task.WaitAsync(TestTimeouts.Default);
        await recorder.WaitForAsync("a:Stopping");
        await stop.CancelAsync();
        await stopping.WaitAsync(TestTimeouts.Default);

        // Assert - past the canceled token the shutdown no longer waits for StoppedAsync, which still runs.
        await recorder.WaitForAsync("a:Stopped");
        Assert.False(unrelated.IsCancellationRequested);
        Assert.Equal(AllPhasesOf("a"), recorder.EntriesOf("a"));
    }

    [Theory]
    [InlineData("None")]
    [InlineData("HookToken")]
    [InlineData("Unrelated")]
    public async Task WhenAStoppingHookAwaitsARefusedDetach_ThenOnlyAnUnrelatedCancellationIsLogged(string cancellation)
    {
        // Arrange
        var (host, context, recorder, root, logger) = await StartHostAsync();
        using var _ = host;
        var person = new Person(context);
        var sibling = new RecordingLifecycleService("s", recorder);
        var siblingAttachment = await person.AttachHostedServiceAsync(() => sibling, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        root.Child = new PersonWithLifecycleService("a", recorder)
        {
            StoppingAction = async hookToken =>
            {
                if (cancellation == "Unrelated")
                {
                    await Task.FromCanceled(new CancellationToken(canceled: true));
                }
                await person.DetachHostedServiceAsync(siblingAttachment, cancellation == "None" ? CancellationToken.None : hookToken);
            }
        };
        await recorder.WaitForAsync("a:Started");

        // Act
        await host.StopAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(AllPhasesOf("s"), recorder.EntriesOf("s"));
        Assert.Equal(AllPhasesOf("a"), recorder.EntriesOf("a"));
        Assert.Equal(cancellation == "Unrelated" ? ["Failed to run StoppingAsync of hosted service a."] : [], logger.Errors);
    }

    [Fact]
    public async Task WhenHostStopsWhileAStartIsDeferred_ThenTheServiceNeverStarts()
    {
        // Arrange
        var (host, context, recorder, root, _) = await StartHostAsync();
        using var _ = host;
        var stoppingGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var a = new PersonWithLifecycleService("a", recorder) { StoppingGate = stoppingGate };
        root.Child = a;
        await recorder.WaitForAsync("a:Started");

        // Registered after the earlier starts, so its deferral is the one of "b" alone.
        var startOfB = new StartupCompletionProbe();
        context.AddService<IStartupCompletion>(startOfB);
        var deferral = context.DeferHostedServiceStarts()!;
        a.Child = new PersonWithLifecycleService("b", recorder);

        // Act
        var stopping = host.StopAsync();
        await recorder.WaitForAsync("a:Stopping");
        deferral.Dispose();
        await startOfB.Released.Task.WaitAsync(TestTimeouts.Default);
        stoppingGate.SetResult();
        await stopping.WaitAsync(TestTimeouts.Default);

        // Assert
        var entries = recorder.EntriesOf("b");
        Assert.DoesNotContain("b:Starting", entries);
        Assert.DoesNotContain("b:Start", entries);
        Assert.DoesNotContain("b:Started", entries);
    }

    [Fact]
    public async Task WhenAStartIsSlow_ThenTheOtherServicesStoppingRunsWithoutWaiting()
    {
        // Arrange
        var (host, _, recorder, root, _) = await StartHostAsync();
        using var _ = host;
        var b = new PersonWithLifecycleService("b", recorder);
        root.Child = b;
        await recorder.WaitForAsync("b:Started");
        var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        b.Child = new PersonWithLifecycleService("a", recorder) { StartGate = startGate, StartIgnoresToken = true };
        await recorder.WaitForAsync("a:Start");

        // Act
        var stopping = host.StopAsync();
        try
        {
            await recorder.WaitForAsync("b:Stopping");
            recorder.Record("test", "StartReleased");
        }
        finally
        {
            startGate.TrySetResult();
        }
        await stopping.WaitAsync(TestTimeouts.Default);

        // Assert
        var entries = recorder.Entries;
        var message = string.Join(", ", entries);
        var startReleasedIndex = entries.IndexOf("test:StartReleased");
        Assert.Equal(AllPhasesOf("a"), recorder.EntriesOf("a"));
        Assert.True(entries.IndexOf("b:Stopping") < startReleasedIndex, message);
        Assert.True(entries.IndexOf("a:Started") > startReleasedIndex, message);
        Assert.True(IndexesOfPhase(entries, "Stop").Min() > entries.IndexOf("a:Stopping"), message);
    }

    [Fact]
    public async Task WhenTheApplicationIsStopped_ThenEveryStoppingCompletesBeforeAnyStop()
    {
        // Arrange
        var (host, _, recorder, root, _) = await StartHostAsync();
        using var _ = host;
        var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
        var stoppingGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var a = new PersonWithLifecycleService("a", recorder) { StoppingGate = stoppingGate };
        root.Child = a;
        await recorder.WaitForAsync("a:Started");

        // Act
        lifetime.StopApplication();
        var shutdown = host.WaitForShutdownAsync();
        await recorder.WaitForAsync("a:Stopping");
        var applicationStoppingFiredBeforeStopping = lifetime.ApplicationStopping.IsCancellationRequested;
        recorder.Record("test", "GateReleased");
        stoppingGate.SetResult();
        await shutdown.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(applicationStoppingFiredBeforeStopping);
        AssertStopPhasesInOrderAfterGateRelease(recorder.Entries, serviceCount: 2);
    }

    [Fact]
    public async Task WhenTheHostIsStoppedTwice_ThenEveryHookRunsOnce()
    {
        // Arrange
        var (host, _, recorder, root, _) = await StartHostAsync();
        using var _ = host;
        root.Child = new PersonWithLifecycleService("a", recorder);
        await recorder.WaitForAsync("a:Started");

        // Act
        await host.StopAsync().WaitAsync(TestTimeouts.Default);
        await host.StopAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(AllPhasesOf("root"), recorder.EntriesOf("root"));
        Assert.Equal(AllPhasesOf("a"), recorder.EntriesOf("a"));
    }

    [Fact]
    public async Task WhenAnAttachedServiceIsDetached_ThenStoppingStopAndStoppedRunInOrder()
    {
        // Arrange
        var (host, context, recorder, _, _) = await StartHostAsync();
        using var _ = host;
        var person = new Person(context);
        var service = new RecordingLifecycleService("a", recorder);
        var attachment = await person.AttachHostedServiceAsync(() => service, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Act
        await person.DetachHostedServiceAsync(attachment, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(AllPhasesOf("a"), recorder.EntriesOf("a"));
        await host.StopAsync().WaitAsync(TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenAnAttachedServicesStoppingThrows_ThenTheDetachRecordsTheFaultAfterEveryStopPhaseRan()
    {
        // Arrange
        var (host, context, recorder, _, logger) = await StartHostAsync();
        using var _ = host;
        var person = new Person(context);
        var service = new RecordingLifecycleService("a", recorder) { ThrowInPhase = "Stopping" };
        var attachment = await person.AttachHostedServiceAsync(() => service, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Act
        var detached = await person.DetachHostedServiceAsync(attachment, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(detached);
        Assert.Equal(AllPhasesOf("a"), recorder.EntriesOf("a"));
        Assert.Equal("a:Stopping failed.", attachment.Fault?.Message);
        Assert.Equal(HostedServiceAttachmentState.Removed, attachment.GetState(out var current));
        Assert.Null(current);
        Assert.Equal("Failed to stop hosted service for subject Namotion.Interceptor.Hosting.Tests.Models.Person.", Assert.Single(logger.Errors));
        await host.StopAsync().WaitAsync(TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenAnAttachedServicesStartingThrows_ThenAttachHostedServiceAsyncThrows()
    {
        // Arrange
        var (host, context, recorder, _, logger) = await StartHostAsync();
        using var _ = host;
        var person = new Person(context);
        var service = new RecordingLifecycleService("a", recorder) { ThrowInPhase = "Starting" };

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => person.AttachHostedServiceAsync(() => service, CancellationToken.None).WaitAsync(TestTimeouts.Default));
        Assert.Equal(["a:Starting", "a:Stopping", "a:Stop", "a:Stopped"], recorder.EntriesOf("a"));
        Assert.Equal("Failed to start hosted service for subject Namotion.Interceptor.Hosting.Tests.Models.Person.", Assert.Single(logger.Errors));
        await host.StopAsync().WaitAsync(TestTimeouts.Default);
    }

    /// <summary>
    /// Starts a host with a subject "root" in its context that holds the children, records as "root" and is
    /// itself started and stopped. <paramref name="configure"/> registers services after the handler.
    /// </summary>
    private static async Task<(IHost Host, IInterceptorSubjectContext Context, LifecycleRecorder Recorder,
        PersonWithLifecycleService Root, RecordingLogger Logger)> StartHostAsync(
        Action<IServiceCollection, IInterceptorSubjectContext, LifecycleRecorder>? configure = null)
    {
        var recorder = new LifecycleRecorder();
        var builder = HostingTestHost.CreateBuilder();
        var logger = new RecordingLogger();
        builder.Logging.AddProvider(new RecordingLoggerProvider(logger));

        var context = HostingTestHost.CreateContext(builder);
        configure?.Invoke(builder.Services, context, recorder);

        var host = builder.Build();
        await host.StartAsync().WaitAsync(TestTimeouts.Default);

        var root = new PersonWithLifecycleService("root", recorder);
        ((IInterceptorSubject)root).Context.AddFallbackContext(context);
        return (host, context, recorder, root, logger);
    }

    /// <summary>
    /// Stops the host and cancels its stop token once "a" is in <see cref="RecordingLifecycleService.StoppingAsync"/>.
    /// </summary>
    private static async Task StopWithTokenCanceledDuringStoppingAsync(IHost host, LifecycleRecorder recorder)
    {
        using var cancellation = new CancellationTokenSource();
        var stopping = host.StopAsync(cancellation.Token);
        await recorder.WaitForAsync("a:Stopping");
        await cancellation.CancelAsync();
        await stopping.WaitAsync(TestTimeouts.Default);
    }

    private static IEnumerable<string> AllPhasesOf(string name)
    {
        return AllPhases.Select(phase => name + ":" + phase);
    }

    /// <summary>
    /// Asserts that every service got each stop phase once, every Stop after the gate release and every
    /// Stopping, and every Stopped after every Stop.
    /// </summary>
    private static void AssertStopPhasesInOrderAfterGateRelease(List<string> entries, int serviceCount)
    {
        var message = string.Join(", ", entries);
        var stoppingIndexes = IndexesOfPhase(entries, "Stopping");
        var stopIndexes = IndexesOfPhase(entries, "Stop");
        var stoppedIndexes = IndexesOfPhase(entries, "Stopped");
        Assert.Equal(serviceCount, stoppingIndexes.Length);
        Assert.Equal(serviceCount, stopIndexes.Length);
        Assert.Equal(serviceCount, stoppedIndexes.Length);
        Assert.True(stopIndexes.Min() > entries.IndexOf("test:GateReleased"), message);
        Assert.True(stopIndexes.Min() > stoppingIndexes.Max(), message);
        Assert.True(stoppedIndexes.Min() > stopIndexes.Max(), message);
    }

    private static int[] IndexesOfPhase(List<string> entries, string phase)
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
