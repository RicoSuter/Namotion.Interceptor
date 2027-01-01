using System.Collections.Concurrent;
using HomeBlaze.Abstractions;
using HomeBlaze.Cameras.Abstractions.Video;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Cameras.Components.Tests.Streaming;

/// <summary>A video source whose frames the test sends. A viewer never misses a frame.</summary>
[InterceptorSubject]
public partial class TestVideoProvider : IVideoStreamProvider, IConfigurable
{
    private readonly ConcurrentDictionary<TestVideoStream, bool> _viewers = new();
    private int _frameCount;
    private int _openCount;

    public string Codec { get; init; } = "avc1.4d0032";

    public int ViewerCount => _viewers.Count;

    /// <summary>Whether every frame was taken by its viewer.</summary>
    public bool IsEverythingRead => _viewers.Keys.All(viewer => viewer.IsEverythingRead);

    /// <summary>How often the video was opened.</summary>
    public int OpenCount => Volatile.Read(ref _openCount);

    /// <summary>Runs before each opening, which fails when it throws.</summary>
    public Func<CancellationToken, Task> Opening { get; set; } = _ => Task.CompletedTask;

    public async Task<IVideoStream> OpenVideoStreamAsync(VideoStreamRequest request, CancellationToken cancellationToken)
    {
        await Opening(cancellationToken);
        var stream = new TestVideoStream(Codec, viewer => _viewers.TryRemove(viewer, out _));
        _viewers.TryAdd(stream, true);
        Interlocked.Increment(ref _openCount);
        return stream;
    }

    Task IConfigurable.ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Sends a key frame to all viewers, 40 ms after the one before.</summary>
    public void Send(ReadOnlyMemory<byte> unit) => Send(unit, TimeSpan.FromMilliseconds(40 * _frameCount++));

    public void Send(ReadOnlyMemory<byte> unit, TimeSpan timestamp)
    {
        var frame = new VideoFrame { Units = [unit], Timestamp = timestamp, IsKeyFrame = true };
        foreach (var viewer in _viewers.Keys)
        {
            viewer.Add(frame);
        }
    }

    /// <summary>Ends the video of all viewers, as when the format changes.</summary>
    public void End()
    {
        foreach (var viewer in _viewers.Keys)
        {
            viewer.End();
        }
    }
}
