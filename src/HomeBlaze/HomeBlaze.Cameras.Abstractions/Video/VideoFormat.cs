namespace HomeBlaze.Cameras.Abstractions.Video;

/// <summary>
/// The format of a video, as a decoder needs it.
/// </summary>
public sealed class VideoFormat
{
    /// <summary>
    /// The codec with its parameters as in RFC 6381, such as "avc1.4d0032". HomeBlaze plays only H.264, whose codec starts
    /// with "avc1.", and shows pictures in place of any other video.
    /// </summary>
    public required string Codec { get; init; }

    /// <summary>
    /// The width of the picture in pixels.
    /// </summary>
    public required int Width { get; init; }

    /// <summary>
    /// The height of the picture in pixels.
    /// </summary>
    public required int Height { get; init; }

    /// <summary>
    /// The parameter sets of the codec, with their header and without start codes or lengths. For H.264, the sequence and
    /// the picture parameter set.
    /// </summary>
    public required IReadOnlyList<ReadOnlyMemory<byte>> ParameterSets { get; init; }
}
