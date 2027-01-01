using System.Text.Json.Serialization;

namespace HomeBlaze.Cameras.Components.LiveVideo;

/// <summary>
/// What the browser does with the live video of a <see cref="CameraVideoView"/>.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<CameraVideoState>))]
public enum CameraVideoState
{
    /// <summary>No picture of the video arrives yet, or none for a few seconds.</summary>
    Connecting,

    /// <summary>The video plays.</summary>
    Live,

    /// <summary>The video cannot be opened or was interrupted, and the browser keeps trying.</summary>
    Error,

    /// <summary>The browser cannot play the video.</summary>
    Unsupported,

    /// <summary>The source is not part of the home anymore, so the browser stopped trying.</summary>
    Gone
}
