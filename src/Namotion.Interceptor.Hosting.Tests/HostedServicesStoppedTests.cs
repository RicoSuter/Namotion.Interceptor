using Namotion.Interceptor.Hosting.Tests.Models;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace Namotion.Interceptor.Hosting.Tests;

public class HostedServicesStoppedTests
{
    [Fact]
    public async Task WhenASubjectWithoutHostedServicesIsDetached_ThenTheWaitCompletesAtOnce()
    {
        await HostingTestHost.RunAsync(context =>
        {
            // Arrange
            var root = new SubjectHolder(context);
            var subject = new Person();
            root.Child = subject;
            root.Child = null;

            // Act
            var wait = subject.WaitForHostedServicesStoppedAsync(CancellationToken.None);

            // Assert
            Assert.True(wait.IsCompleted);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task WhenAHostedSubjectIsDetached_ThenTheWaitCompletesOnlyAfterItsStopReturned()
    {
        await HostingTestHost.RunAsync(async context =>
        {
            // Arrange
            var root = new SubjectHolder(context);
            var subject = new StopGatedHostedSubject();
            root.Child = subject;
            await AsyncTestHelpers.WaitUntilAsync(() => subject.StartCount == 1);
            root.Child = null;

            // Act
            var wait = subject.WaitForHostedServicesStoppedAsync(CancellationToken.None);
            await AsyncTestHelpers.WaitUntilAsync(() => subject.StopCount == 1);
            var completedWhileStopHeld = wait.IsCompleted;
            subject.StopGate.SetResult();
            await wait.WaitAsync(TestTimeouts.Default);

            // Assert
            Assert.False(completedWhileStopHeld);
            Assert.True(subject.StopReturned);
        });
    }

    [Fact]
    public async Task WhenASubjectWithAnAttachmentIsDetached_ThenTheWaitCoversTheAttachmentsStopAndDispose()
    {
        await HostingTestHost.RunAsync(async context =>
        {
            // Arrange
            var root = new SubjectHolder(context);
            var subject = new Person();
            ScriptedBackgroundService? service = null;
            subject.AttachHostedService(() => service = new ScriptedBackgroundService(token => Task.Delay(Timeout.Infinite, token)));
            root.Child = subject;
            await AsyncTestHelpers.WaitUntilAsync(() => Volatile.Read(ref service) is not null);
            root.Child = null;

            // Act
            await subject.WaitForHostedServicesStoppedAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

            // Assert
            Assert.NotNull(service);
            Assert.Equal(1, service.StopCount);
            Assert.True(service.IsDisposed);
        });
    }

    [Fact]
    public async Task WhenAnAttachmentIsDetachedExplicitlyDuringTheWait_ThenTheWaitCompletesAfterItsStop()
    {
        await HostingTestHost.RunAsync(async context =>
        {
            // Arrange
            var root = new SubjectHolder(context);
            var subject = new Person();
            ScriptedBackgroundService? service = null;
            var attachment = subject.AttachHostedService(() => service = new ScriptedBackgroundService(token => Task.Delay(Timeout.Infinite, token)));
            root.Child = subject;
            await AsyncTestHelpers.WaitUntilAsync(() => attachment.Current is not null);
            var wait = subject.WaitForHostedServicesStoppedAsync(CancellationToken.None);
            var completedWhileRunning = wait.IsCompleted;

            // Act
            subject.DetachHostedService(attachment);
            root.Child = null;
            await wait.WaitAsync(TestTimeouts.Default);

            // Assert
            Assert.False(completedWhileRunning);
            Assert.NotNull(service);
            Assert.True(service.IsDisposed);
        });
    }

    [Fact]
    public async Task WhenAnActivatedSubjectIsDetached_ThenTheWaitCoversTheActivatedService()
    {
        await HostingTestHost.RunAsync(async context =>
        {
            // Arrange
            var root = new SubjectHolder(context);
            var subject = new HostedActivatableSubject();
            root.Child = subject;
            var activation = Assert.Single(subject.GetHostedServiceAttachments());
            await AsyncTestHelpers.WaitUntilAsync(() => activation.Current is not null);
            var service = Assert.IsType<ScriptedBackgroundService>(activation.Current);
            root.Child = null;

            // Act
            await subject.WaitForHostedServicesStoppedAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

            // Assert
            Assert.Equal(1, service.StopCount);
            Assert.True(service.IsDisposed);
        });
    }

    [Fact]
    public async Task WhenTheTokenIsCanceled_ThenTheWaitIsCanceledAndTheStopStillRuns()
    {
        await HostingTestHost.RunAsync(async context =>
        {
            // Arrange
            var root = new SubjectHolder(context);
            var subject = new StopGatedHostedSubject();
            root.Child = subject;
            await AsyncTestHelpers.WaitUntilAsync(() => subject.StartCount == 1);
            root.Child = null;
            using var cancellation = new CancellationTokenSource();
            var wait = subject.WaitForHostedServicesStoppedAsync(cancellation.Token);
            await AsyncTestHelpers.WaitUntilAsync(() => subject.StopCount == 1);

            // Act
            await cancellation.CancelAsync();

            // Assert
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait.WaitAsync(TestTimeouts.Default));
            subject.StopGate.SetResult();
            await subject.WaitForHostedServicesStoppedAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
            Assert.True(subject.StopReturned);
        });
    }

    [Fact]
    public async Task WhenTheWaitIsCalled_ThenNoSlotIsCreated()
    {
        await HostingTestHost.RunAsync(async context =>
        {
            // Arrange
            var root = new SubjectHolder(context);
            var subject = new Person();
            root.Child = subject;
            root.Child = null;

            // Act
            await subject.WaitForHostedServicesStoppedAsync(CancellationToken.None);

            // Assert
            Assert.False(((IInterceptorSubject)subject).Data.ContainsKey((null, "Namotion.Hosting.SubjectSlot")));
            Assert.False(((IInterceptorSubject)subject).Data.ContainsKey((null, "Namotion.Hosting.HostedServiceAttachments")));
        });
    }

    [Fact]
    public async Task WhenTheWaitStartsInALifecycleHandlerThatRunsBeforeTheHostingHandler_ThenItStillCoversTheStop()
    {
        // Arrange
        var builder = HostingTestHost.CreateBuilder();
        var context = InterceptorSubjectContext
            .Create()
            .WithContextInheritance();
        var waitStarter = new WaitStartingLifecycleHandler();
        context.AddService<ILifecycleHandler>(waitStarter);
        context.WithHostedServices(builder.Services);
        var host = builder.Build();
        await host.StartAsync();

        try
        {
            var root = new SubjectHolder(context);
            var subject = new StopGatedHostedSubject();
            root.Child = subject;
            await AsyncTestHelpers.WaitUntilAsync(() => subject.StartCount == 1);

            // Act
            root.Child = null;
            var wait = waitStarter.Wait;
            await AsyncTestHelpers.WaitUntilAsync(() => subject.StopCount == 1);
            var completedWhileStopHeld = wait?.IsCompleted;
            subject.StopGate.SetResult();

            // Assert
            Assert.NotNull(wait);
            Assert.False(completedWhileStopHeld);
            await wait.WaitAsync(TestTimeouts.Default);
            Assert.True(subject.StopReturned);
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Fact]
    public async Task WhenALifecycleServiceIsDetached_ThenTheWaitCoversStoppingStopAndStopped()
    {
        await HostingTestHost.RunAsync(async context =>
        {
            // Arrange
            var recorder = new LifecycleRecorder();
            var root = new SubjectHolder(context);
            var subject = new PersonWithLifecycleService("a", recorder);
            root.Child = subject;
            await recorder.WaitForAsync("a:Started");
            root.Child = null;

            // Act
            await subject.WaitForHostedServicesStoppedAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

            // Assert
            Assert.Equal(["a:Stopping", "a:Stop", "a:Stopped"], recorder.EntriesOf("a").Skip(3));
        });
    }
}
