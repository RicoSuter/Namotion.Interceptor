namespace HomeBlaze.Abstractions.Common;

/// <summary>
/// Describes the picture that a caller asks an image provider for.
/// </summary>
public sealed record ImageRequest
{
    /// <summary>
    /// The largest width in pixels that the caller needs, or null for no limit. Must be at least 1.
    /// </summary>
    public int? MaximumWidth
    {
        get;
        init => field = value is < 1
            ? throw new ArgumentOutOfRangeException(nameof(MaximumWidth), value, "The maximum width must be at least 1.")
            : value;
    }

    /// <summary>
    /// The largest height in pixels that the caller needs, or null for no limit. Must be at least 1.
    /// </summary>
    public int? MaximumHeight
    {
        get;
        init => field = value is < 1
            ? throw new ArgumentOutOfRangeException(nameof(MaximumHeight), value, "The maximum height must be at least 1.")
            : value;
    }
}
