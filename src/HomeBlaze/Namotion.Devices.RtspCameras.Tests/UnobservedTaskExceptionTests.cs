using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using HomeBlaze.Abstractions;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.RtspCameras.Tests.Testing;
using Namotion.Interceptor.Testing;

namespace Namotion.Devices.RtspCameras.Tests;

// Runs alone and collects the garbage of earlier tests before it listens, so only its own tasks can be reported.
[Collection(nameof(NonParallelCollection))]
public class UnobservedTaskExceptionTests
{
    [Fact]
    public async Task WhenCameraClosesAfterAskingForLogin_ThenNoTaskExceptionIsUnobserved()
    {
        // Act
        var unobserved = await CollectUnobservedExceptionsAsync(OpenWhileCameraClosesAsync);

        // Assert
        Assert.Empty(unobserved);
    }

    [Fact]
    public async Task WhenCaptureFailsAfterItsCallerCanceled_ThenNoTaskExceptionIsUnobserved()
    {
        // Act
        var unobserved = await CollectUnobservedExceptionsAsync(FailAfterCallerCanceledAsync);

        // Assert
        Assert.Empty(unobserved);
    }

    [Fact]
    public async Task WhenCaptureWithoutCameraFailsAfterItsCallerCanceled_ThenNoTaskExceptionIsUnobserved()
    {
        // Act
        var unobserved = await CollectUnobservedExceptionsAsync(FailOnceAfterCallerCanceledAsync);

        // Assert
        Assert.Empty(unobserved);
    }

    // Not inlined, like the next ones, so that no task of the scenario stays reachable from the caller's frame during the collection.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task OpenWhileCameraClosesAsync()
    {
        TestRtspServer? closingServer = null;
        await using var server = new TestRtspServer { Username = "viewer", Password = "secret", AnswerInstead = _ => AskAndClose() };
        closingServer = server;
        for (var attempt = 0; attempt < 20; attempt++)
        {
            await server.GetFailureAsync();
        }

        IEnumerable<byte[]> AskAndClose()
        {
            yield return Encoding.ASCII.GetBytes($"RTSP/1.0 401 Unauthorized\r\nCSeq: 1\r\nWWW-Authenticate: {TestRtspServer.DigestChallenge}\r\n\r\n");
            closingServer?.DropConnections();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task FailAfterCallerCanceledAsync()
    {
        var answers = new TaskCompletionSource();
        await using var server = new TestRtspServer
        {
            AnswerInstead = _ =>
            {
                answers.Task.Wait(TestTimeouts.Default);
                return ["RTSP/1.0 500 Error\r\nCSeq: 1\r\n\r\n"u8.ToArray()];
            }
        };
        var camera = new RtspCamera(NullLogger<RtspCamera>.Instance) { StreamUrl = server.Url.AbsoluteUri };
        await camera.StartAsync(CancellationToken.None);

        using var cancellation = new CancellationTokenSource();
        var capture = camera.CaptureImageAsync(cancellation.Token);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => capture.WaitAsync(TestTimeouts.Default));

        answers.SetResult();
        await AsyncTestHelpers.WaitUntilAsync(() => camera.Status == ServiceStatus.Unavailable);
    }

    /// <summary>The caller leaves while the failed capture still ends its session.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task FailOnceAfterCallerCanceledAsync()
    {
        using var cancellation = new CancellationTokenSource();
        var isCallerWaiting = new TaskCompletionSource();
        await using var server = new TestRtspServer
        {
            AnswerInstead = method =>
            {
                // A first call can be slower than the camera, and would then get the failure of the finished capture.
                isCallerWaiting.Task.Wait(TestTimeouts.Default);
                if (method == "TEARDOWN")
                {
                    cancellation.Cancel();
                }

                return method == "PLAY" ? ["RTSP/1.0 500 Error\r\nCSeq: 3\r\n\r\n"u8.ToArray()] : null;
            }
        };

        var capture = RtspCamera.CaptureOnceAsync(server.Url.AbsoluteUri, null, null, RtspAuthentication.Digest, cancellation.Token);
        isCallerWaiting.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => capture.WaitAsync(TestTimeouts.Default));
        await AsyncTestHelpers.WaitUntilAsync(() => server.OpenConnectionCount == 0);
    }

    private static async Task<IReadOnlyCollection<Exception>> CollectUnobservedExceptionsAsync(Func<Task> scenario)
    {
        CollectGarbage();
        var unobserved = new ConcurrentQueue<Exception>();
        void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs args) => unobserved.Enqueue(args.Exception);

        TaskScheduler.UnobservedTaskException += OnUnobserved;
        try
        {
            await scenario();

            // The code after an await runs on the stack of the scenario, which keeps its tasks reachable until it is left.
            for (var attempt = 0; attempt < 3; attempt++)
            {
                await Task.Yield();
                CollectGarbage();
            }
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= OnUnobserved;
        }

        return unobserved;
    }

    private static void CollectGarbage()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }
}
