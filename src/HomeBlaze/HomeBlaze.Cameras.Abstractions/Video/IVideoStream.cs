namespace HomeBlaze.Cameras.Abstractions.Video;

/// <summary>
/// Live video that was opened for one viewer. Disposing it leaves the video and also ends the reader.
/// </summary>
public interface IVideoStream : IAsyncDisposable
{
    /// <summary>
    /// The format of all frames of this stream.
    /// </summary>
    VideoFormat Format { get; }

    /// <summary>
    /// Returns the frames, starting with a key frame, for a single reader. A reader that is too slow misses frames and
    /// continues with a key frame. It waits while the source has lost its connection, and ends when the format changes or
    /// the source is changed, stopped or removed. Open a new stream then.
    /// </summary>
    IAsyncEnumerable<VideoFrame> ReadFramesAsync(CancellationToken cancellationToken);
}
