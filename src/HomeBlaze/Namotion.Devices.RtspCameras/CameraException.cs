namespace Namotion.Devices.RtspCameras;

/// <summary>A camera cannot be reached, or sends something that cannot be used.</summary>
public sealed class CameraException(string message, Exception? innerException = null) : Exception(message, innerException)
{
    /// <summary>Whether the camera did not accept the login, or wants one and none is configured.</summary>
    internal bool IsLoginRefused { get; init; }
}
