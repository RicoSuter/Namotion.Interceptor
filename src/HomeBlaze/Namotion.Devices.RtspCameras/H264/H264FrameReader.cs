using System.Buffers;
using System.Buffers.Binary;

namespace Namotion.Devices.RtspCameras.H264;

/// <summary>
/// Turns the RTP payloads of an H.264 stream (RFC 6184: single unit, STAP-A and FU-A) into pictures. Starts with a key
/// frame, and again after a picture with missing parts, because the pictures up to the next key frame depend on it.
/// Throws <see cref="CameraException"/> for damaged or too large input, after which the instance must not be used.
/// </summary>
internal sealed class H264FrameReader
{
    private const int MaximumFrameBytes = 4 * 1024 * 1024;
    private const int MaximumFrameUnits = 1024; // Some cameras cut a picture into units of the size of a packet

    private readonly ArrayBufferWriter<byte> _fragment = new();
    private readonly List<ReadOnlyMemory<byte>> _slices = [];

    private H264Format? _description; // Null once a picture was returned
    private byte[]? _sequenceParameterSet;
    private byte[]? _pictureParameterSet;
    private uint _timestamp;
    private int _frameBytes;
    private int _frameUnits;
    private bool _isIncomplete;
    private bool _needsKeyFrame = true;

    public H264FrameReader(H264Format? format)
    {
        Format = format;
        _description = format;
        _sequenceParameterSet = format?.SequenceParameterSet;
        _pictureParameterSet = format?.PictureParameterSet;
    }

    /// <summary>The format of the pictures, null until both parameter sets are known.</summary>
    public H264Format? Format { get; private set; }

    /// <summary>Call this when payloads are missing before the next one. The picture before the gap is then dropped, and the one after it too when its first slice is missing.</summary>
    public void AddGap()
    {
        _isIncomplete = true;
        _fragment.ResetWrittenCount();
    }

    /// <summary>
    /// Adds a payload and returns the picture before it, when the timestamp shows that this picture has ended. Incomplete
    /// pictures are not returned. When the payload that ends a picture is damaged, the exception is thrown instead and the
    /// picture is lost.
    /// </summary>
    public H264Frame? Add(ReadOnlySpan<byte> payload, uint timestamp)
    {
        if (payload.Length < 2)
        {
            return null;
        }

        // The marker bit does not end a picture: cameras set it on every slice, or before a unit of the same picture.
        var completed = timestamp != _timestamp ? CompleteFrame() : null;
        _timestamp = timestamp;

        // Checked before anything is copied.
        _frameBytes += payload.Length;
        if (_frameBytes > MaximumFrameBytes)
        {
            throw new CameraException("The camera sent a picture that is too large.");
        }

        switch (payload[0] & 0x1F)
        {
            case <= 23:
                AddUnits(payload);
                break;
            case 24:
                AddAggregatedUnits(payload[1..]);
                break;
            case 28:
                AddFragment(payload);
                break;
        }

        return completed;
    }

    private void AddAggregatedUnits(ReadOnlySpan<byte> units)
    {
        while (units.Length >= 2)
        {
            int size = BinaryPrimitives.ReadUInt16BigEndian(units);
            units = units[2..];
            if (size > units.Length)
            {
                throw new CameraException("The camera sent a damaged video packet.");
            }

            AddUnits(units[..size]);
            units = units[size..];
        }
    }

    private void AddFragment(ReadOnlySpan<byte> payload)
    {
        var header = payload[1];
        if ((header & 0x80) != 0)
        {
            _isIncomplete |= _fragment.WrittenCount > 0;
            _fragment.ResetWrittenCount();
            _fragment.Write([(byte)((payload[0] & 0xE0) | (header & 0x1F))]);
        }

        if (_fragment.WrittenCount == 0)
        {
            _isIncomplete = true;
            return;
        }

        _fragment.Write(payload[2..]);
        if ((header & 0x40) != 0)
        {
            AddUnits(_fragment.WrittenSpan);
            _fragment.ResetWrittenCount();
        }
    }

    /// <summary>Some cameras send several units as one, with start codes between them, which a valid unit cannot contain.</summary>
    private void AddUnits(ReadOnlySpan<byte> units)
    {
        ReadOnlySpan<byte> startCode = [0, 0, 1];
        while (!units.IsEmpty)
        {
            var end = units.IndexOf(startCode);
            var unit = end < 0 ? units : units[..end].TrimEnd((byte)0);
            if (!unit.IsEmpty)
            {
                AddUnit(unit);
            }

            units = end < 0 ? [] : units[(end + startCode.Length)..];
        }
    }

    private void AddUnit(ReadOnlySpan<byte> unit)
    {
        if (++_frameUnits > MaximumFrameUnits)
        {
            throw new CameraException("The camera sent a picture with too many parts.");
        }

        var type = unit[0] & 0x1F;
        if (type is 1 or 5)
        {
            // The first slice of a picture starts at macroblock 0, which is a single set bit.
            _isIncomplete |= _slices.Count == 0 && (unit.Length < 2 || (unit[1] & 0x80) == 0);
            _slices.Add(unit.ToArray());
        }
        else if (type == 7)
        {
            SetParameterSet(ref _sequenceParameterSet, _description?.SequenceParameterSet, unit);
        }
        else if (type == 8)
        {
            SetParameterSet(ref _pictureParameterSet, _description?.PictureParameterSet, unit);
        }
    }

    private void SetParameterSet(ref byte[]? parameterSet, byte[]? described, ReadOnlySpan<byte> unit)
    {
        if (unit.SequenceEqual(parameterSet))
        {
            if (parameterSet == described)
            {
                parameterSet = unit.ToArray(); // Comes from the video now, so another one does not replace it
            }

            return;
        }

        // The description of a camera can be outdated, so the video replaces what comes from there until pictures were handed out.
        if (parameterSet is not null && parameterSet != described)
        {
            throw new CameraException("The camera changed the video format or uses several formats at once, which is not supported.");
        }

        parameterSet = unit.ToArray();
        if (_sequenceParameterSet is not null && _pictureParameterSet is not null)
        {
            Format = H264Format.Parse(_sequenceParameterSet, _pictureParameterSet);
        }
    }

    private H264Frame? CompleteFrame()
    {
        H264Frame? frame = null;
        var isKeyFrame = _slices.Exists(slice => (slice.Span[0] & 0x1F) == 5);
        if (_isIncomplete || _fragment.WrittenCount > 0)
        {
            _needsKeyFrame = true;
        }
        else if (_slices.Count > 0 && Format is not null && (isKeyFrame || !_needsKeyFrame))
        {
            frame = new H264Frame([.. _slices], _timestamp, isKeyFrame);
            _needsKeyFrame = false;
            _description = null;
        }

        _slices.Clear();
        _fragment.ResetWrittenCount();
        _frameBytes = 0;
        _frameUnits = 0;
        _isIncomplete = false;
        return frame;
    }
}
