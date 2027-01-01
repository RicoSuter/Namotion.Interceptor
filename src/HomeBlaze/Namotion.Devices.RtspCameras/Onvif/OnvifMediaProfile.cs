using HomeBlaze.Cameras.Abstractions;

namespace Namotion.Devices.RtspCameras.Onvif;

/// <summary>One way in which a camera offers its video.</summary>
/// <param name="Token">What the camera calls the profile in requests.</param>
/// <param name="StreamUrl">The address of the stream on the host of ONVIF, or null when the video is not in H.264.</param>
/// <param name="Width">The width in pixels, 0 when the camera names none.</param>
/// <param name="Height">The height in pixels, 0 when the camera names none.</param>
/// <param name="Codec">The video format as the camera writes it, such as H264, or null.</param>
/// <param name="Movement">What the camera can move with the profile, or null when it is nothing.</param>
/// <param name="VideoSource">What the video shows, such as one of several lenses, or null.</param>
/// <param name="CanPanAndTiltToPosition">Whether the camera can move to a pan and tilt position with the profile.</param>
/// <param name="CanZoomToPosition">Whether the camera can move to a zoom position with the profile.</param>
internal sealed record OnvifMediaProfile(
    string Token, Uri? StreamUrl, int Width, int Height, string? Codec, CameraMovementCapabilities? Movement, string? VideoSource,
    bool CanPanAndTiltToPosition = false, bool CanZoomToPosition = false)
{
    public bool IsH264 => string.Equals(Codec, "H264", StringComparison.OrdinalIgnoreCase);

    public bool IsH265 => string.Equals(Codec, "H265", StringComparison.OrdinalIgnoreCase);

    public long PixelCount => (long)Width * Height;
}
