namespace HomeBlaze.Cameras.Components.LiveVideo;

/// <summary>
/// What a <see cref="CameraVideoView"/> knows about its live video.
/// </summary>
/// <param name="State">What the browser does with the video.</param>
/// <param name="Error">Why there is no video in the state <see cref="CameraVideoState.Error"/>, otherwise null.</param>
public sealed record CameraVideoStatus(CameraVideoState State, string? Error = null);
