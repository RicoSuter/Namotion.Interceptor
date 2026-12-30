namespace HomeBlaze.Cameras.Abstractions.Video;

/// <summary>
/// One encoded picture of a video. It is shared by all viewers.
/// </summary>
public sealed record VideoFrame
{
    /// <summary>
    /// The units of the codec that make up the picture, such as the slices of H.264, without start codes or lengths.
    /// </summary>
    public required IReadOnlyList<ReadOnlyMemory<byte>> Units { get; init; }

    /// <summary>
    /// When the picture is shown, relative to the other frames of the stream. It increases with every frame, and the first
    /// frame can have any value.
    /// </summary>
    public required TimeSpan Timestamp { get; init; }

    /// <summary>
    /// Whether the picture can be decoded without the frames before it.
    /// </summary>
    public required bool IsKeyFrame { get; init; }
}
