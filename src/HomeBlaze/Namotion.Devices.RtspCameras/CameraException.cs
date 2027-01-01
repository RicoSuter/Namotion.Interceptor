namespace Namotion.Devices.RtspCameras;

/// <summary>A camera cannot be reached, or sends something that cannot be used.</summary>
public sealed class CameraException(string message, Exception? innerException = null) : Exception(message, innerException);
