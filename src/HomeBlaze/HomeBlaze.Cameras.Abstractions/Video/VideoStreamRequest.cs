namespace HomeBlaze.Cameras.Abstractions.Video;

/// <summary>
/// Describes the video that a caller asks a provider for.
/// </summary>
public sealed record VideoStreamRequest
{
    /// <summary>
    /// The wanted resolution. A source that has only one ignores it.
    /// </summary>
    public VideoResolution Resolution { get; init; }
}
