using System.Text.Json.Serialization;

namespace HomeBlaze.Abstractions.Common;

/// <summary>
/// Represents an immutable image with its binary data and content type.
/// </summary>
/// <remarks>
/// JSON holds only the content type, the size and the capture time, not the data. An image cannot be read from JSON.
/// </remarks>
[JsonConverter(typeof(ImageJsonConverter))]
public sealed record Image
{
    /// <summary>
    /// The raw image data.
    /// </summary>
    public required ReadOnlyMemory<byte> Data { get; init; }

    /// <summary>
    /// The MIME content type (e.g., "image/jpeg", "image/png").
    /// </summary>
    public required string ContentType { get; init; }

    /// <summary>
    /// When the picture was taken, or null when the source does not say.
    /// </summary>
    public DateTimeOffset? CapturedAt { get; init; }

    /// <summary>
    /// Returns the content type and the size, without the data.
    /// </summary>
    public override string ToString() => $"{ContentType}, {Data.Length} bytes";
}
