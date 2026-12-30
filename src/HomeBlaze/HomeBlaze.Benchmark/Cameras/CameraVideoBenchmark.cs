using System;
using System.Buffers;
using System.Linq;
using BenchmarkDotNet.Attributes;
using HomeBlaze.Cameras.Abstractions.Video;
using Namotion.Devices.RtspCameras.H264;

namespace HomeBlaze.Benchmark.Cameras;

/// <summary>
/// The work for one picture of live video, which has the size of an average picture of 3 Mbit/s at 15 pictures per second:
/// once per connection (<see cref="ReadPicture"/>) and once per viewer (<see cref="WriteFragment"/>).
/// </summary>
[MemoryDiagnoser]
public class CameraVideoBenchmark
{
    private const int PictureSize = 25_000;
    private const int PayloadSize = 1400;

    private readonly H264FrameReader _reader = new(new H264Format([0x67], [0x68], 2560, 1440, "avc1.4d0032"));
    private readonly ArrayBufferWriter<byte> _fragment = new();
    private byte[][] _payloads = null!;
    private ReadOnlyMemory<byte>[] _slices = null!;
    private uint _timestamp;

    [GlobalSetup]
    public void Setup()
    {
        // A slice of a key frame that starts at the first macroblock. The rest is neither read nor a start code.
        byte[] slice = [0x65, .. Enumerable.Repeat((byte)0xAA, PictureSize)];
        _slices = [slice];

        // As FU-A payloads (RFC 6184), of which the first and the last one are marked.
        var parts = slice.Skip(1).Chunk(PayloadSize).ToArray();
        _payloads = parts
            .Select((part, index) => (byte[])[0x7C, (byte)(5 | (index == 0 ? 0x80 : 0) | (index == parts.Length - 1 ? 0x40 : 0)), .. part])
            .ToArray();
    }

    /// <summary>Puts the packets of a picture together, and returns the picture before it.</summary>
    [Benchmark]
    public object? ReadPicture()
    {
        H264Frame? frame = null;
        _timestamp += 6000;
        foreach (var payload in _payloads)
        {
            frame = _reader.Add(payload, _timestamp) ?? frame;
        }

        return frame;
    }

    [Benchmark]
    public void WriteFragment()
    {
        _fragment.ResetWrittenCount();
        FragmentedMp4.WriteFragment(_fragment, 1, 6000, 6000, _slices, isKeyFrame: true);
    }
}
