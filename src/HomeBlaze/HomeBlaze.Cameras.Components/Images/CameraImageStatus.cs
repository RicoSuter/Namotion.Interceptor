namespace HomeBlaze.Cameras.Components.Images;

/// <summary>
/// What a <see cref="CameraImageView"/> knows about the picture it shows.
/// </summary>
/// <param name="CapturedAt">When the picture was taken, or null without a picture or when its source does not say.</param>
/// <param name="Error">Why there is no newer picture, or null when the last request did not fail.</param>
public sealed record CameraImageStatus(DateTimeOffset? CapturedAt, string? Error);
