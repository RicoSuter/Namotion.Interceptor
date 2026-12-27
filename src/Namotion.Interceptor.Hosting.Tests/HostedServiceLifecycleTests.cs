using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Hosting.Handler;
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
        // A short bound for something that must not happen: the second stop returning while the first is held.
        var secondStopReturnedEarly = await Task.WhenAny(secondStop, Task.Delay(TimeSpan.FromMilliseconds(200))) == secondStop;
        // The host fires ApplicationStopping right after the handler's StoppingAsync returns.
        var secondStopPassedStopping = lifetime.ApplicationStopping.IsCancellationRequested;
        recorder.Record("test", "GateReleased");
        stoppingGate.SetResult();
        await Task.WhenAll(firstStop, secondStop).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(secondStopReturnedEarly);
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
        var errorsBeforeTheHookReturned = logger.Errors.Count;

        // Act
        stoppingGate.SetResult();

        // Assert
        Assert.Equal(0, errorsBeforeTheHookReturned);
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

        // Assert - the failure is logged before StopAsync and StoppedAsync run.
        await recorder.WaitForAsync("a:Stopped");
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
        Assert.Null(((IInterceptorSubject)b).TryGetSubjectSlot()?.Owner);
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
        Assert.Empty(((IInterceptorSubject)caller).GetHostedServiceAttachments());
        if (detach)
        {
            // Stopped by the shutdown in its stop phase, not by the refused detach ahead of the StoppingAsync of "a".
            Assert.True(entries.IndexOf("c:Stop") > entries.IndexOf("test:GateReleased"), string.Join(", ", entries));
        }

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
        var entries = recorder.Entries;
        Assert.Equal(AllPhasesOf("s"), recorder.EntriesOf("s"));
        Assert.Equal(AllPhasesOf("a"), recorder.EntriesOf("a"));
        Assert.True(entries.IndexOf("s:Stop") > IndexesOfPhase(entries, "Stopping").Max(), string.Join(", ", entries));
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

    [Fact]
    public async Task WhenASubjectLeavesTheGraphAfterItsShutdownStop_ThenItsStoppedAsyncRunsAndItsInstanceIsDisposed()
    {
        // Arrange
        var (host, context, recorder, _, logger) = await StartHostAsync();
        using var _ = host;
        var stopHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clearer = new ChildClearingHostedSubject { StopHold = stopHold.Task };
        var b = new PersonWithLifecycleService("b", recorder);
        clearer.Child = b;
        ((IInterceptorSubject)clearer).Context.AddFallbackContext(context);
        await b.AttachHostedServiceAsync(() => new DisposableRecordingLifecycleService("d", recorder), CancellationToken.None)
            .WaitAsync(TestTimeouts.Default);
        await recorder.WaitForAsync("b:Started", "d:Started");

        // Act - "b" and its attachment leave the graph after the shutdown stopped them, ahead of the stopped phase.
        var stopping = host.StopAsync();
        await recorder.WaitForAsync("b:Stop", "d:Stop");
        stopHold.SetResult();
        await stopping.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(AllPhasesOf("b"), recorder.EntriesOf("b"));
        Assert.Equal([.. AllPhasesOf("d"), "d:StoppedReturned", "d:Disposed"], recorder.EntriesOf("d"));
        Assert.Empty(logger.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAServiceAttachesOrDetachesAfterTheShutdownWithAnUnrelatedToken_ThenTheRefusedCallCompletesCanceled(bool detach)
    {
        // Arrange
        var (host, context, recorder, _, _) = await StartHostAsync();
        using var _ = host;
        using var unrelated = new CancellationTokenSource();
        var person = new Person(context);
        var attachment = await person.AttachHostedServiceAsync(() => new RecordingLifecycleService("a", recorder), CancellationToken.None)
            .WaitAsync(TestTimeouts.Default);
        await host.StopAsync().WaitAsync(TestTimeouts.Default);

        // Act & Assert
        Task call = detach
            ? person.DetachHostedServiceAsync(attachment, unrelated.Token)
            : person.AttachHostedServiceAsync(() => new RecordingLifecycleService("b", recorder), unrelated.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call.WaitAsync(TestTimeouts.Default));
        Assert.Empty(recorder.EntriesOf("b"));
    }

    [Theory]
    [InlineData("Stopping")]
    [InlineData("Stopped")]
    public async Task WhenTheShutdownAbandonsAHookAtItsToken_ThenTheInstanceIsDisposedOnlyAfterTheHookReturns(string phase)
    {
        // Arrange
        var (host, context, recorder, _, _) = await StartHostAsync();
        using var _ = host;
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var person = new Person(context);
        var service = new DisposableRecordingLifecycleService("d", recorder)
        {
            StoppingGate = phase == "Stopping" ? hold : null,
            StoppingIgnoresToken = true,
            StoppingAction = _ =>
            {
                recorder.Record("d", "StoppingReturned");
                return Task.CompletedTask;
            },
            StoppedHold = phase == "Stopped" ? hold.Task : null
        };
        await person.AttachHostedServiceAsync(() => service, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        using var cancellation = new CancellationTokenSource();

        // Act
        var stopping = host.StopAsync(cancellation.Token);
        await recorder.WaitForAsync("d:" + phase);
        await cancellation.CancelAsync();
        await stopping.WaitAsync(TestTimeouts.Default);

        // Past the shutdown's own StoppedAsync, which the abandoned StoppingAsync does not hold.
        await recorder.WaitForAsync(phase == "Stopping" ? "d:StoppedReturned" : "d:Stopped");
        var disposed = recorder.WaitForAsync("d:Disposed");
        // A short bound for something that must not happen: without the chain, the dispose follows at once.
        var disposedWhileTheHookRan = await Task.WhenAny(disposed, Task.Delay(TimeSpan.FromMilliseconds(200))) == disposed;
        hold.SetResult();
        await disposed;

        // Assert
        var entries = recorder.Entries;
        var returned = phase == "Stopping" ? "d:StoppingReturned" : "d:StoppedReturned";
        Assert.False(disposedWhileTheHookRan, string.Join(", ", entries));
        Assert.True(entries.IndexOf("d:Disposed") > entries.IndexOf(returned), string.Join(", ", entries));
        Assert.Single(recorder.EntriesOf("d"), "d:Disposed");
    }

    [Fact]
    public async Task WhenAStopWithACanceledTokenRacesTheStoppingPhase_ThenItsStopPhasesWaitForThatPhase()
    {
        // Arrange
        var (host, context, recorder, root, _) = await StartHostAsync();
        using var _ = host;
        var stoppingGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        root.Child = new PersonWithLifecycleService("a", recorder) { StoppingGate = stoppingGate };
        await recorder.WaitForAsync("a:Started");
        var handler = context.TryGetService<HostedServiceHandler>()!;

        // Act
        var stoppingPhase = handler.StoppingAsync(CancellationToken.None);
        await recorder.WaitForAsync("a:Stopping");
        var stop = handler.StopAsync(new CancellationToken(canceled: true));
        // A short bound for something that must not happen: without the wait, the stop returns at once.
        var stopReturnedEarly = await Task.WhenAny(stop, Task.Delay(TimeSpan.FromMilliseconds(200))) == stop;
        recorder.Record("test", "GateReleased");
        stoppingGate.SetResult();
        await stoppingPhase.WaitAsync(TestTimeouts.Default);
        await stop.WaitAsync(TestTimeouts.Default);
        await recorder.WaitForAsync("root:Stopped", "a:Stopped");

        // Assert
        var entries = recorder.Entries;
        Assert.False(stopReturnedEarly);
        Assert.True(entries.IndexOf("root:Stop") > entries.IndexOf("test:GateReleased"), string.Join(", ", entries));
    }

    [Fact]
    public async Task WhenTheStoppingHookOfARemovalDuringTheShutdownAwaitsARefusedDetach_ThenNothingIsLogged()
    {
        // Arrange
        var (host, context, recorder, root, logger) = await StartHostAsync();
        using var _ = host;
        var person = new Person(context);
        var siblingAttachment = await person.AttachHostedServiceAsync(() => new RecordingLifecycleService("s", recorder), CancellationToken.None)
            .WaitAsync(TestTimeouts.Default);
        root.Child = new PersonWithLifecycleService("a", recorder)
        {
            StoppingAction = _ => person.DetachHostedServiceAsync(siblingAttachment, CancellationToken.None)
        };
        await recorder.WaitForAsync("a:Started");
        var handler = context.TryGetService<HostedServiceHandler>()!;

        // "a" leaves the graph once the shutdown began, ahead of the stopping phase, so its removal calls its StoppingAsync.
        handler.DrainTestHook = () =>
        {
            root.Child = null;
            return Task.CompletedTask;
        };

        // Act
        await host.StopAsync().WaitAsync(TestTimeouts.Default);
        await recorder.WaitForAsync("a:Stopped");

        // Assert
        Assert.Equal(AllPhasesOf("a"), recorder.EntriesOf("a"));
        Assert.Equal(AllPhasesOf("s"), recorder.EntriesOf("s"));
        Assert.Empty(logger.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAFactoryInstanceIsStoppedByTheHostOrADetach_ThenItIsDisposedAfterItsStoppedAsync(bool detach)
    {
        // Arrange
        var (host, context, recorder, _, _) = await StartHostAsync();
        using var _ = host;
        var person = new Person(context);
        var attachment = await person.AttachHostedServiceAsync(() => new DisposableRecordingLifecycleService("d", recorder), CancellationToken.None)
            .WaitAsync(TestTimeouts.Default);

        // Act
        if (detach)
        {
            await person.DetachHostedServiceAsync(attachment, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        }

        await host.StopAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal([.. AllPhasesOf("d"), "d:StoppedReturned", "d:Disposed"], recorder.EntriesOf("d"));
    }

    [Fact]
    public async Task WhenTheHostIsDisposedWithoutBeingStopped_ThenEveryHookRunsOnce()
    {
        // Arrange
        var (host, _, recorder, root, _) = await StartHostAsync();
        root.Child = new PersonWithLifecycleService("a", recorder);
        await recorder.WaitForAsync("a:Started");

        // Act
        host.Dispose();

        // Assert
        Assert.Equal(AllPhasesOf("root"), recorder.EntriesOf("root"));
        Assert.Equal(AllPhasesOf("a"), recorder.EntriesOf("a"));
    }

    [Fact]
    public async Task WhenTheHandlerIsDisposedWhileItsStoppingPhaseRuns_ThenItStopsOnceThatPhaseEnded()
    {
        // Arrange
        var (host, context, recorder, root, _) = await StartHostAsync();
        using var _ = host;
        var stoppingGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        root.Child = new PersonWithLifecycleService("a", recorder) { StoppingGate = stoppingGate };
        await recorder.WaitForAsync("a:Started");
        var handler = context.TryGetService<HostedServiceHandler>()!;
        var stoppingPhase = handler.StoppingAsync(CancellationToken.None);
        await recorder.WaitForAsync("a:Stopping");

        // Act
        var disposing = handler.DisposeAsync().AsTask();
        recorder.Record("test", "GateReleased");
        stoppingGate.SetResult();
        await Task.WhenAll(stoppingPhase, disposing).WaitAsync(TestTimeouts.Default);

        // Assert
        AssertStopPhasesInOrderAfterGateRelease(recorder.Entries, serviceCount: 2);
    }

    [Fact]
    public async Task WhenABackgroundServiceWithHooksFaultsWhileRunning_ThenEveryStopHookRunsAndTheExecutionFaultIsKept()
    {
        // Arrange
        var (host, context, recorder, _, _) = await StartHostAsync();
        using var _ = host;
        var person = new Person(context);

        // Act
        var attachment = await person.AttachHostedServiceAsync(
                () => new FaultingLifecycleBackgroundService(recorder) { StoppingThrows = true }, CancellationToken.None)
            .WaitAsync(TestTimeouts.Default);
        await recorder.WaitForAsync("f:Stopped");
        await AsyncTestHelpers.WaitUntilAsync(() => attachment.GetState(out var current) == HostedServiceAttachmentState.Faulted && current is null);

        // Assert
        Assert.Equal(AllPhasesOf("f"), recorder.EntriesOf("f"));
        Assert.Equal("f:Execute failed.", attachment.Fault?.Message);
        await host.StopAsync().WaitAsync(TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenTheHandlerIsDisposedWhileAStoppingHookHangsPastTheTimeout_ThenItStillStopsTheOtherServices()
    {
        // Arrange
        var (host, context, recorder, root, _) = await StartHostAsync();
        using var _ = host;
        var stoppingGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        root.Child = new PersonWithLifecycleService("a", recorder) { StoppingGate = stoppingGate, StoppingIgnoresToken = true };
        await recorder.WaitForAsync("a:Started");
        var handler = context.TryGetService<HostedServiceHandler>()!;
        handler.DisposeTimeout = TimeSpan.FromMilliseconds(100);
        var stoppingPhase = handler.StoppingAsync(CancellationToken.None);
        await recorder.WaitForAsync("a:Stopping", "root:Stopping");

        // Act
        await handler.DisposeAsync().AsTask().WaitAsync(TestTimeouts.Default);

        // Assert - "root" is stopped past the timeout, and "a" once its hook returned, behind it on its own queue.
        await recorder.WaitForAsync("root:Stopped");
        Assert.DoesNotContain("a:Stop", recorder.Entries);
        stoppingGate.SetResult();
        await stoppingPhase.WaitAsync(TestTimeouts.Default);
        await recorder.WaitForAsync("a:Stopped");
        Assert.Equal(AllPhasesOf("root"), recorder.EntriesOf("root"));
        Assert.Equal(AllPhasesOf("a"), recorder.EntriesOf("a"));
    }

    [Fact]
    public async Task WhenTheShutdownKeepsAnAwaitedAttachsStartFromRunning_ThenTheAttachCompletesCanceledAndIsRemoved()
    {
        // Arrange
        var (host, context, recorder, _, _) = await StartHostAsync();
        using var _ = host;
        var person = new Person(context);
        var deferral = context.DeferHostedServiceStarts()!;
        var attaching = person.AttachHostedServiceAsync(() => new RecordingLifecycleService("a", recorder), CancellationToken.None);

        // Act
        await host.StopAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => attaching.WaitAsync(TestTimeouts.Default));
        Assert.Empty(recorder.EntriesOf("a"));
        Assert.Empty(person.GetHostedServiceAttachments());
        deferral.Dispose();
    }

    [Fact]
    public async Task WhenAnExplicitDetachEnqueuedItsStopJustBeforeTheShutdownBegan_ThenItIsNotReportedAsRefused()
    {
        // Arrange
        var (host, context, recorder, _, _) = await StartHostAsync();
        using var _ = host;
        var person = new Person(context);
        var attachment = await person.AttachHostedServiceAsync(() => new RecordingLifecycleService("a", recorder), CancellationToken.None)
            .WaitAsync(TestTimeouts.Default);
        var handler = context.TryGetService<HostedServiceHandler>()!;
        Task? stoppingPhase = null;
        handler.DetachEnqueuedTestHook = () =>
        {
            handler.DetachEnqueuedTestHook = null;
            stoppingPhase = handler.StoppingAsync(CancellationToken.None);
        };

        // Act
        var detached = await person.DetachHostedServiceAsync(attachment, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(detached);
        Assert.True(handler.IsShuttingDown);
        Assert.Equal(AllPhasesOf("a"), recorder.EntriesOf("a"));
        await stoppingPhase!.WaitAsync(TestTimeouts.Default);
        await host.StopAsync().WaitAsync(TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenASubjectRunsInAPrivateContext_ThenItsStoppingAsyncRunsBeforeAnyHostedServiceStops()
    {
        // Arrange
        var recorder = new LifecycleRecorder();
        var builder = HostingTestHost.CreateBuilder();
        builder.Services.AddSingleton(recorder);
        builder.Services.AddSubject<RecordingLifecycleSubject>();
        // Registered after the subject, so the host stops it first.
        builder.Services.AddHostedService(_ => new RecordingLifecycleService("h", recorder));
        using var host = builder.Build();
        await host.StartAsync().WaitAsync(TestTimeouts.Default);
        await recorder.WaitForAsync("p:Started", "h:Started");

        // Act
        await host.StopAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        var entries = recorder.Entries;
        Assert.Equal(AllPhasesOf("p"), recorder.EntriesOf("p"));
        Assert.True(entries.IndexOf("p:Stopping") < entries.IndexOf("h:Stop"), string.Join(", ", entries));
    }

    [Fact]
    public async Task WhenStoppingAsyncIsCalledTwice_ThenTheSecondCallReturnsOnceTheStoppingPhaseEnded()
    {
        // Arrange
        var (host, context, recorder, root, _) = await StartHostAsync();
        using var _ = host;
        root.Child = new PersonWithLifecycleService("a", recorder);
        await recorder.WaitForAsync("a:Started");
        var handler = context.TryGetService<HostedServiceHandler>()!;
        await handler.StoppingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Act - nothing has called StopAsync, which alone ends the shutdown.
        await handler.StoppingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(["a:Starting", "a:Start", "a:Started", "a:Stopping"], recorder.EntriesOf("a"));
        await host.StopAsync().WaitAsync(TestTimeouts.Default);
        Assert.Equal(AllPhasesOf("a"), recorder.EntriesOf("a"));
    }

    [Fact]
    public async Task WhenTheStoppedHookOfAnInstanceARemovalFinishesAwaitsARefusedDetach_ThenNothingIsLogged()
    {
        // Arrange
        var (host, context, recorder, _, logger) = await StartHostAsync();
        using var _ = host;
        var person = new Person(context);
        var siblingAttachment = await person.AttachHostedServiceAsync(() => new RecordingLifecycleService("s", recorder), CancellationToken.None)
            .WaitAsync(TestTimeouts.Default);
        var stopHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clearer = new ChildClearingHostedSubject { StopHold = stopHold.Task };
        var b = new PersonWithLifecycleService("b", recorder);
        clearer.Child = b;
        ((IInterceptorSubject)clearer).Context.AddFallbackContext(context);
        await b.AttachHostedServiceAsync(
                () => new DisposableRecordingLifecycleService("d", recorder)
                {
                    StoppedAction = () => person.DetachHostedServiceAsync(siblingAttachment, CancellationToken.None)
                },
                CancellationToken.None)
            .WaitAsync(TestTimeouts.Default);
        await recorder.WaitForAsync("b:Started", "d:Started");

        // Act - "b" leaves the graph after the shutdown stopped it, so its removal runs the StoppedAsync of "d".
        var stopping = host.StopAsync();
        await recorder.WaitForAsync("b:Stop", "d:Stop");
        stopHold.SetResult();
        await stopping.WaitAsync(TestTimeouts.Default);
        await recorder.WaitForAsync("d:Disposed");

        // Assert
        Assert.Empty(logger.Errors);
    }

    [Fact]
    public async Task WhenAStoppingHookAwaitsARefusedDetachUnderAnUncancelableShutdownToken_ThenNothingIsLogged()
    {
        // Arrange
        var (host, context, recorder, root, logger) = await StartHostAsync();
        using var _ = host;
        var person = new Person(context);
        var siblingAttachment = await person.AttachHostedServiceAsync(() => new RecordingLifecycleService("s", recorder), CancellationToken.None)
            .WaitAsync(TestTimeouts.Default);
        root.Child = new PersonWithLifecycleService("a", recorder)
        {
            StoppingAction = hookToken => person.DetachHostedServiceAsync(siblingAttachment, hookToken)
        };
        await recorder.WaitForAsync("a:Started");
        var handler = context.TryGetService<HostedServiceHandler>()!;

        // Act
        await handler.StoppingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await handler.StopAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(AllPhasesOf("a"), recorder.EntriesOf("a"));
        Assert.Equal(AllPhasesOf("s"), recorder.EntriesOf("s"));
        Assert.Empty(logger.Errors);
    }

    [Fact]
    public async Task WhenAnAwaitedAttachsStartIsSkippedOutsideTheShutdown_ThenTheAttachSucceeds()
    {
        // Arrange
        var (host, context, recorder, root, _) = await StartHostAsync();
        using var _ = host;
        var p = new PersonWithLifecycleService("p", recorder);
        root.Child = p;
        await recorder.WaitForAsync("p:Started");
        var deferral = context.DeferHostedServiceStarts()!;
        var attaching = p.AttachHostedServiceAsync(() => new RecordingLifecycleService("a", recorder), CancellationToken.None);

        // Act - "p" leaves the graph while the start is deferred, so the start is skipped without any shutdown.
        root.Child = null;
        deferral.Dispose();
        var attachment = await attaching.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Contains(attachment, p.GetHostedServiceAttachments());
        Assert.Empty(recorder.EntriesOf("a"));
        await host.StopAsync().WaitAsync(TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenARemovalStopsAnInstanceWhoseStoppingAsyncTheShutdownAbandoned_ThenItIsDisposedOnlyAfterThatHookReturns()
    {
        // Arrange
        var (host, context, recorder, root, _) = await StartHostAsync();
        using var _ = host;
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var p = new PersonWithLifecycleService("p", recorder);
        root.Child = p;
        await p.AttachHostedServiceAsync(
                () => new DisposableRecordingLifecycleService("d", recorder)
                {
                    StoppingGate = hold,
                    StoppingIgnoresToken = true,
                    StoppingAction = _ =>
                    {
                        recorder.Record("d", "StoppingReturned");
                        return Task.CompletedTask;
                    }
                },
                CancellationToken.None)
            .WaitAsync(TestTimeouts.Default);
        var handler = context.TryGetService<HostedServiceHandler>()!;
        using var cancellation = new CancellationTokenSource();
        var stoppingPhase = handler.StoppingAsync(cancellation.Token);
        await recorder.WaitForAsync("d:Stopping");
        await cancellation.CancelAsync();
        await stoppingPhase.WaitAsync(TestTimeouts.Default);

        // Act - "p" and "d" leave the graph before the stop phases, so a removal stops "d" while its StoppingAsync runs.
        root.Child = null;
        await recorder.WaitForAsync("d:StoppedReturned");
        var disposed = recorder.WaitForAsync("d:Disposed");
        // A short bound for something that must not happen: without the chain, the dispose follows at once.
        var disposedWhileTheHookRan = await Task.WhenAny(disposed, Task.Delay(TimeSpan.FromMilliseconds(200))) == disposed;
        hold.SetResult();
        await disposed;

        // Assert
        var entries = recorder.Entries;
        Assert.False(disposedWhileTheHookRan, string.Join(", ", entries));
        Assert.True(entries.IndexOf("d:Disposed") > entries.IndexOf("d:StoppingReturned"), string.Join(", ", entries));
        await host.StopAsync().WaitAsync(TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenARefusedCallWithAnUnrelatedTokenFollowsAShutdownUnderAnUncancelableToken_ThenItCompletesCanceled()
    {
        // Arrange
        var (host, context, recorder, _, _) = await StartHostAsync();
        using var _ = host;
        using var unrelated = new CancellationTokenSource();
        var person = new Person(context);
        var handler = context.TryGetService<HostedServiceHandler>()!;
        await handler.StoppingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await handler.StopAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => person
            .AttachHostedServiceAsync(() => new RecordingLifecycleService("a", recorder), unrelated.Token)
            .WaitAsync(TestTimeouts.Default));
        Assert.Empty(recorder.EntriesOf("a"));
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
