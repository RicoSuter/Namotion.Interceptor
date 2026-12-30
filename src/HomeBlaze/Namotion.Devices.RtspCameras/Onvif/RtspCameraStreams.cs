namespace Namotion.Devices.RtspCameras.Onvif;

/// <summary>The addresses of the streams that a camera offers in H.264.</summary>
/// <param name="Full">The address of the stream with the largest picture.</param>
/// <param name="Low">The address of the stream with the smallest picture, or null when there is no other one.</param>
public sealed record RtspCameraStreams(string Full, string? Low);
