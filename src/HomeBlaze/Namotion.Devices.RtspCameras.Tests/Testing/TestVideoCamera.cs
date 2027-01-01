using System.Collections.Concurrent;
using Namotion.Devices.RtspCameras.H264;
using Namotion.Devices.RtspCameras.Rtsp;
using Namotion.Devices.RtspCameras.Streaming;
using Namotion.Interceptor.Testing;

namespace Namotion.Devices.RtspCameras.Tests.Testing;

/// <summary>A camera in memory with a <see cref="SharedStream"/>, whose clock and pictures are controlled by the test.</summary>
internal sealed class TestVideoCamera : IDisposable
{
    private readonly ConcurrentQueue<(bool IsStreaming, string? Problem)> _changes = new();
    private readonly CancellationTokenSource _stopping = new();
    private int _openCount;
    private int _connectionCount;
    private int _mostConnections;
    private volatile TestVideoConnection? _latestConnection;

    public TestVideoCamera()
    {
        var options = new RtspConnectionOptions(new Uri("rtsp://192.168.1.123:554/stream1"), null, null, RtspAuthentication.Digest);
        Stream = new SharedStream(options, OpenAsync, TimeSpan.FromSeconds(10), Clock, (isStreaming, failure) => _changes.Enqueue((isStreaming, failure?.Message)), _stopping.Token);
    }

    public TimerRecordingTimeProvider Clock { get; } = new();

    public SharedStream Stream { get; }

    public H264Format Format { get; set; } = CreateFormat(1);

    /// <summary>Runs before each opening, which fails when it throws.</summary>
    public Func<CancellationToken, Task>? Opening { get; set; }

    /// <summary>Holds the closing of the connections that are opened from now on.</summary>
    public Task Closing { get; set; } = Task.CompletedTask;

    /// <summary>What the stream reported so far.</summary>
    public IReadOnlyList<(bool IsStreaming, string? Problem)> Changes => [.. _changes];

    /// <summary>How often the stream tried to open a connection.</summary>
    public int OpenCount => Volatile.Read(ref _openCount);

    /// <summary>The connection that was opened last, also when it is closed.</summary>
    public TestVideoConnection? LatestConnection => _latestConnection;

    /// <summary>How many connections are open now.</summary>
    public int ConnectionCount => Volatile.Read(ref _connectionCount);

    /// <summary>How many connections were open at the same time at most.</summary>
    public int MostConnections => Volatile.Read(ref _mostConnections);

    public static H264Format CreateFormat(byte variant) => new([7, variant], [8, variant], 640, 360, "avc1.4d0032");

    public void Stop() => _stopping.Cancel();

    /// <summary>The connection that was opened as the given one, counted from 1.</summary>
    public async Task<TestVideoConnection> WaitForConnectionAsync(int number = 1)
    {
        await AsyncTestHelpers.WaitUntilAsync(() => OpenCount == number && ConnectionCount == 1, pollInterval: TimeSpan.FromMilliseconds(5));
        return _latestConnection!;
    }

    public Task WaitForClosedConnectionAsync() =>
        AsyncTestHelpers.WaitUntilAsync(() => ConnectionCount == 0, pollInterval: TimeSpan.FromMilliseconds(5));

    /// <summary>Opens the video for the first viewer, for which the connection sends a key frame with the timestamp 0.</summary>
    public async Task<(TestVideoViewer Viewer, TestVideoConnection Connection)> StartAsync()
    {
        var opening = OpenViewerAsync(CancellationToken.None);
        var connection = await WaitForConnectionAsync();
        connection.Send(0, isKeyFrame: true);
        var viewer = await opening;
        await viewer.ReadAsync();
        return (viewer, connection);
    }

    public async Task<TestVideoViewer> OpenViewerAsync(CancellationToken cancellationToken = default) =>
        new(await Stream.OpenAsync(cancellationToken).WaitAsync(TestTimeouts.Default, CancellationToken.None));

    public void Dispose()
    {
        _stopping.Cancel();
        _stopping.Dispose();
    }

    private async Task<IH264Source> OpenAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _openCount);
        if (Opening is not null)
        {
            await Opening(cancellationToken);
        }

        var connection = new TestVideoConnection(Format, () => Interlocked.Decrement(ref _connectionCount)) { Closing = Closing };
        _latestConnection = connection;
        RecordConnectionCount(Interlocked.Increment(ref _connectionCount));
        return connection;
    }

    private void RecordConnectionCount(int count)
    {
        var most = MostConnections;
        while (count > most && Interlocked.CompareExchange(ref _mostConnections, count, most) != most)
        {
            most = MostConnections;
        }
    }
}
