using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using HomeBlaze.Abstractions.Common;
using Namotion.Devices.RtspCameras.H264;
using Namotion.Devices.RtspCameras.Tests.Testing;

namespace HomeBlaze.Benchmark.Cameras;

/// <summary>One picture on a tile: a key frame with 640x360 pixels is decoded and written as JPEG.</summary>
[MemoryDiagnoser]
public class CameraPictureBenchmark
{
    private H264Format _format = null!;
    private H264Frame _keyFrame = null!;

    [GlobalSetup]
    public void Setup()
    {
        var units = H264Fixture.LoadPictures("ball-high.h264")[0];
        _format = H264Format.Parse(units.First(unit => (unit[0] & 0x1F) == 7), units.First(unit => (unit[0] & 0x1F) == 8));
        _keyFrame = new H264Frame([.. units.Where(unit => (unit[0] & 0x1F) == 5)], 0, IsKeyFrame: true);
    }

    [Benchmark]
    public Task<byte[]> DecodeToJpeg() =>
        KeyFrameDecoder.DecodeToJpegAsync(_format, _keyFrame, new ImageRequest(), CancellationToken.None);
}
