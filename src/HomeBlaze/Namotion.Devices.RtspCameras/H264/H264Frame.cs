namespace Namotion.Devices.RtspCameras.H264;

/// <summary>One picture: its slices without start codes, and its RTP timestamp.</summary>
internal sealed record H264Frame(IReadOnlyList<ReadOnlyMemory<byte>> Slices, uint Timestamp, bool IsKeyFrame);
