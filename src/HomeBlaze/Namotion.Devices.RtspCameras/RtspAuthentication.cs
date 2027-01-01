namespace Namotion.Devices.RtspCameras;

/// <summary>How the login may be sent to a camera.</summary>
public enum RtspAuthentication
{
    /// <summary>Only as a digest, so that the password never crosses the network.</summary>
    Digest,

    /// <summary>As a digest when the camera offers it, otherwise in readable form.</summary>
    Basic
}
