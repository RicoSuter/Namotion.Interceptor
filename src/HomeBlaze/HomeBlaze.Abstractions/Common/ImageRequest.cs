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
        init
        {
            if (value is { } width)
            {
                ArgumentOutOfRangeException.ThrowIfLessThan(width, 1, nameof(MaximumWidth));
            }

            field = value;
        }
    }

    /// <summary>
    /// The largest height in pixels that the caller needs, or null for no limit. Must be at least 1.
    /// </summary>
    public int? MaximumHeight
    {
        get;
        init
        {
            if (value is { } height)
            {
                ArgumentOutOfRangeException.ThrowIfLessThan(height, 1, nameof(MaximumHeight));
            }

            field = value;
        }
    }
}
