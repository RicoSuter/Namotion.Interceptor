using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.RtspCameras.H264;
using Namotion.Devices.RtspCameras.Rtsp;
using Namotion.Interceptor.Testing;

namespace Namotion.Devices.RtspCameras.Tests.Testing;

internal static class RtspConnectionTestHelpers
{
    /// <summary>Opens the stream with the login of the server, unless another password is given.</summary>
    public static Task<RtspConnection> OpenAsync(
        this TestRtspServer server,
        RtspAuthentication authentication = RtspAuthentication.Digest,
        string? password = null,
        TimeProvider? timeProvider = null,
        CancellationToken cancellationToken = default)
    {
        var options = new RtspConnectionOptions(server.Url, server.Username, password ?? server.Password, authentication);
        return RtspConnection.OpenAsync(options, timeProvider ?? TimeProvider.System, cancellationToken).WaitAsync(TestTimeouts.Default, CancellationToken.None);
    }

    public static async Task<List<H264Frame>> ReadFramesAsync(this RtspConnection connection, int count)
    {
        using var timeout = new CancellationTokenSource(TestTimeouts.Default);
        var frames = new List<H264Frame>();
        await foreach (var frame in connection.ReadFramesAsync(timeout.Token))
        {
            frames.Add(frame);
            if (frames.Count == count)
            {
                break;
            }
        }

        return frames;
    }

    /// <summary>Reads until the connection fails, and returns the failure.</summary>
    public static Task<CameraException> ReadToFailureAsync(this RtspConnection connection) =>
        Assert.ThrowsAsync<CameraException>(() => connection.ReadFramesAsync(int.MaxValue));

    /// <summary>Opens the stream and reads until it fails, and checks that the failure is private.</summary>
    public static async Task<CameraException> GetFailureAsync(
        this TestRtspServer server,
        RtspAuthentication authentication = RtspAuthentication.Digest,
        string? password = null)
    {
        var failure = await Assert.ThrowsAsync<CameraException>(async () =>
        {
            await using var connection = await server.OpenAsync(authentication, password);
            await connection.ReadFramesAsync(int.MaxValue);
        });

        AssertIsPrivate(server, failure, password);
        return failure;
    }

    /// <summary>Advances second by second until the task is completed, and returns by how much.</summary>
    public static async Task<TimeSpan> AdvanceUntilCompletedAsync(this FakeTimeProvider timeProvider, Task task)
    {
        var start = timeProvider.GetUtcNow();
        await AsyncTestHelpers.WaitUntilAsync(() =>
        {
            timeProvider.Advance(TimeSpan.FromSeconds(1));
            return task.IsCompleted;
        });

        return timeProvider.GetUtcNow() - start;
    }

    /// <summary>Checks that nothing in the failure names the path, the user or the password.</summary>
    [AssertionMethod]
    public static void AssertIsPrivate(TestRtspServer server, CameraException failure, string? password = null)
    {
        string?[] secrets = [server.Url.AbsolutePath, server.Username, server.Password, password];
        Assert.All(secrets.OfType<string>(), secret => Assert.DoesNotContain(secret, failure.ToString(), StringComparison.Ordinal));
    }

    /// <summary>The message of a failure of the server, which always starts with its host and port.</summary>
    public static string GetMessage(this TestRtspServer server, string problem) =>
        $"The camera at {server.Url.Host}:{server.Url.Port} {problem}";
}
