namespace Namotion.Devices.RtspCameras;

/// <summary>Which stream of a camera its images are taken from.</summary>
public enum ImageResolution
{
    /// <summary>The stream in full resolution.</summary>
    Full,

    /// <summary>The stream in low resolution, for small devices. Without one, the stream in full resolution.</summary>
    Low
}
