using Namotion.Devices.RtspCameras.H264;
using Rtsp.Messages;
using Rtsp.Rtp;

namespace Namotion.Devices.RtspCameras.Rtsp;

/// <summary>Turns the data of a connection into the pictures of its video.</summary>
internal sealed class VideoTrack
{
    private readonly RtspConnectionOptions _options;
    private readonly H264FrameReader _frameReader;
    private readonly int _payloadType;
    private readonly int _channel;

    private uint? _source;
    private ushort _nextSequenceNumber;

    /// <param name="description">What the camera says about the video.</param>
    /// <param name="setup">The answer to SETUP, in which the camera names the channel.</param>
    /// <param name="options">The camera, for the messages.</param>
    public VideoTrack(VideoDescription description, RtspResponse setup, RtspConnectionOptions options)
    {
        _options = options;
        _frameReader = new H264FrameReader(description.Format);
        _payloadType = description.PayloadType;
        if (!setup.Headers.TryGetValue("Transport", out var text) || text is null)
        {
            return;
        }

        // SharpRTSP reads the names of the protocols only in upper case.
        var transport = RtspTransport.Parse(text.Replace(" ", "").ToUpperInvariant());
        if (transport is { LowerTransport: RtspTransport.LowerTransportType.UDP, Interleaved: null })
        {
            throw options.CreateException("sends its video only over UDP, which is not supported.");
        }

        _channel = transport.Interleaved?.First ?? 0;
    }

    public H264Format? Format => _frameReader.Format;

    /// <summary>
    /// Returns whether the data belongs to the video, and the picture that it completes, if any. Throws exceptions of any
    /// type for damaged data.
    /// </summary>
    public bool TryAdd(RtspData data, out H264Frame? frame)
    {
        frame = null;
        if (data.Channel != _channel)
        {
            return false;
        }

        var packet = new RtpPacket(data.Data.Span);
        if (!packet.IsWellFormed)
        {
            return false;
        }

        // Packets of another type from the same source are numbered together with those of the video.
        var isVideo = packet.PayloadType == _payloadType;
        if (!isVideo && packet.Ssrc != _source)
        {
            return false;
        }

        if (_source is not null && packet.SequenceNumber != _nextSequenceNumber)
        {
            _frameReader.AddGap();
        }

        _source = packet.Ssrc;
        _nextSequenceNumber = (ushort)(packet.SequenceNumber + 1);
        if (!isVideo)
        {
            return false;
        }

        try
        {
            frame = _frameReader.Add(packet.Payload, packet.Timestamp);
            return true;
        }
        catch (CameraException exception)
        {
            throw _options.CreateException($"sends video that cannot be used. {exception.Message}", exception);
        }
    }
}
