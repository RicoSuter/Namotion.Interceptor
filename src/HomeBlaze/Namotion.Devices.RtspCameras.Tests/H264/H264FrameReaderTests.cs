using Namotion.Devices.RtspCameras.H264;
using Namotion.Devices.RtspCameras.Tests.Testing;

namespace Namotion.Devices.RtspCameras.Tests.H264;

public class H264FrameReaderTests
{
    private const int MaximumFrameBytes = 4 * 1024 * 1024;

    private static readonly byte[] KeySlice = [0x65, 0x88, 1];
    private static readonly byte[] SecondKeySlice = [0x65, 0x40, 2];
    private static readonly byte[] Slice = [0x41, 0x9A, 3];

    [Theory]
    [InlineData("ball-high.h264", "single")]
    [InlineData("ball-high.h264", "aggregated")]
    [InlineData("ball-high.h264", "fragmented")]
    [InlineData("ball-baseline.h264", "single")]
    [InlineData("ball-baseline.h264", "aggregated")]
    [InlineData("ball-baseline.h264", "fragmented")]
    public void WhenStreamIsPacked_ThenEveryPictureComesBack(string fixture, string packing)
    {
        // Arrange
        var pictures = H264Fixture.LoadPictures(fixture);
        var reader = new H264FrameReader(null);
        var frames = new List<H264Frame>();

        // Act
        for (var index = 0; index < pictures.Count; index++)
        {
            foreach (var payload in Pack(pictures[index], packing))
            {
                if (reader.Add(payload, (uint)index * H264Fixture.TimestampStep) is { } frame)
                {
                    frames.Add(frame);
                }
            }
        }

        // Assert
        Assert.Equal(60, pictures.Count);
        Assert.Equal(pictures.Count - 1, frames.Count);
        for (var index = 0; index < frames.Count; index++)
        {
            var expectedSlices = pictures[index].Where(unit => (unit[0] & 0x1F) is 1 or 5);
            Assert.Equal(expectedSlices, ToArrays(frames[index]));
            Assert.Equal((uint)index * H264Fixture.TimestampStep, frames[index].Timestamp);
            Assert.Equal(index % 15 == 0, frames[index].IsKeyFrame);
        }
    }

    [Fact]
    public void WhenKeyFrameIsFollowedByUnitWithSameTimestamp_ThenOnePictureComesOut()
    {
        // Arrange
        var reader = CreateReader();

        // Act
        var first = reader.Add(KeySlice, 0);
        var second = reader.Add([0x06, 5, 1], 0);
        var third = reader.Add(Slice, 1);

        // Assert
        Assert.Null(first);
        Assert.Null(second);
        Assert.NotNull(third);
        Assert.Equal([KeySlice], ToArrays(third));
        Assert.True(third.IsKeyFrame);
        Assert.Equal(0u, third.Timestamp);
    }

    [Fact]
    public void WhenPictureHasTwoSlices_ThenOnePictureHasBoth()
    {
        // Arrange
        var reader = CreateReader();

        // Act
        var first = reader.Add(KeySlice, 7);
        var second = reader.Add(SecondKeySlice, 7);
        var picture = reader.Add(Slice, 8);

        // Assert
        Assert.Null(first);
        Assert.Null(second);
        Assert.Equal([KeySlice, SecondKeySlice], ToArrays(picture));
    }

    [Fact]
    public void WhenPictureComesBeforeFirstKeyFrame_ThenItIsDropped()
    {
        // Arrange
        var reader = CreateReader();

        // Act
        reader.Add(Slice, 0);
        var beforeKeyFrame = reader.Add(KeySlice, 1);
        var keyFrame = reader.Add(Slice, 2);
        var afterKeyFrame = reader.Add(Slice, 3);

        // Assert
        Assert.Null(beforeKeyFrame);
        Assert.True(keyFrame?.IsKeyFrame);
        Assert.False(afterKeyFrame?.IsKeyFrame);
    }

    [Fact]
    public void WhenPictureHasNoSlices_ThenItIsDropped()
    {
        // Arrange
        var reader = CreateReader();
        reader.Add(KeySlice, 0);
        reader.Add([0x06, 5, 1], 1);

        // Act
        var picture = reader.Add(Slice, 2);

        // Assert
        Assert.Null(picture);
    }

    [Fact]
    public void WhenAggregationSizeExceedsPacket_ThenThrows()
    {
        // Arrange
        var reader = CreateReader();

        // Act & Assert
        Assert.Throws<CameraException>(() => reader.Add([0x78, 0x10, 0x00, 0x65, 0x88], 0));
    }

    [Fact]
    public void WhenAggregationIsFilledWithZeros_ThenItsUnitsAreRead()
    {
        // Arrange
        var reader = CreateReader();
        reader.Add([.. H264Fixture.PackAggregated([KeySlice, SecondKeySlice]).Single(), 0, 0, 0], 0);

        // Act
        var picture = reader.Add(Slice, 1);

        // Assert
        Assert.Equal([KeySlice, SecondKeySlice], ToArrays(picture));
    }

    [Fact]
    public void WhenAggregationContainsEmptyUnit_ThenTheUnitsAfterItAreRead()
    {
        // Arrange
        var reader = CreateReader();
        reader.Add([.. H264Fixture.PackAggregated([KeySlice, [], SecondKeySlice]).Single()], 0);

        // Act
        var picture = reader.Add(Slice, 1);

        // Assert
        Assert.Equal([KeySlice, SecondKeySlice], ToArrays(picture));
    }

    [Theory]
    [InlineData("single")]
    [InlineData("aggregated")]
    [InlineData("fragmented")]
    public void WhenUnitContainsStartCodes_ThenItIsSplit(string packing)
    {
        // Arrange
        var units = H264Fixture.LoadPictures("ball-high.h264")[0];
        var parameterSets = units.Where(unit => (unit[0] & 0x1F) is 7 or 8).ToArray();
        byte[] unit = [0, 0, 0, 1, .. parameterSets[0], 0, 0, 0, 1, .. parameterSets[1], 0, 0, 1, 0, 0, 1, .. KeySlice, 0, 0, 1, .. SecondKeySlice, 0, 0, 1];
        var reader = new H264FrameReader(null);

        // Act
        foreach (var payload in Pack([unit], packing))
        {
            reader.Add(payload, 0);
        }

        var picture = reader.Add(Slice, 1);

        // Assert
        Assert.Equal([KeySlice, SecondKeySlice], ToArrays(picture));
        Assert.Equal(parameterSets, [reader.Format!.SequenceParameterSet, reader.Format.PictureParameterSet]);
    }

    [Fact]
    public void WhenUnitWithStartCodesExceedsLimit_ThenThrows()
    {
        // Arrange
        var reader = CreateReader();
        byte[] part = [.. Slice, 0, 0, 1];
        byte[] unit = [.. Enumerable.Repeat(part, 1025).SelectMany(bytes => bytes)];

        // Act & Assert
        Assert.Throws<CameraException>(() => reader.Add(unit, 0));
    }

    [Fact]
    public void WhenFragmentNeverEnds_ThenThrowsAtFourMegabytes()
    {
        // Arrange
        var reader = CreateReader();
        byte[] start = [0x7C, 0x85, .. new byte[1022]];
        byte[] continuation = [0x7C, 0x05, .. new byte[1022]];
        reader.Add(start, 0);
        for (var size = start.Length; size < MaximumFrameBytes; size += continuation.Length)
        {
            reader.Add(continuation, 0);
        }

        // Act & Assert
        Assert.Throws<CameraException>(() => reader.Add(continuation, 0));
    }

    [Fact]
    public void WhenEveryPictureStaysWithinLimits_ThenLimitsStartOverWithEveryPicture()
    {
        // Arrange
        var reader = CreateReader();
        byte[] large = [0x65, 0x80, .. new byte[MaximumFrameBytes - 2]];

        // Act
        reader.Add(large, 0);
        var first = reader.Add(large, 1);
        var second = reader.Add(large, 2);

        // Assert
        Assert.NotNull(first);
        Assert.NotNull(second);
    }

    public static TheoryData<string, byte[][]> IncompletePictures => new()
    {
        { "first slice is missing", [SecondKeySlice] },
        { "start of fragments is missing", [KeySlice, [0x7C, 0x05, 1], [0x7C, 0x45, 2]] },
        { "end of fragments is missing", [KeySlice, [0x7C, 0x85, 1]] },
        { "end of fragments is missing before others", [KeySlice, [0x7C, 0x85, 1], [0x7C, 0x85, 1], [0x7C, 0x45, 2]] }
    };

    [Theory]
    [MemberData(nameof(IncompletePictures))]
    public void WhenKeyFrameIsIncomplete_ThenPicturesStartWithTheNextOne(string reason, byte[][] payloads)
    {
        // Arrange
        var reader = CreateReader();
        foreach (var payload in payloads)
        {
            reader.Add(payload, 0);
        }

        // Act
        var timestamps = ReadTimestamps(reader, (1, Slice), (2, Slice), (3, KeySlice), (4, Slice), (5, Slice));

        // Assert
        Assert.True(timestamps is [3, 4], reason);
    }

    [Fact]
    public void WhenPayloadsAreMissingBetweenPictures_ThenPicturesStartWithTheNextKeyFrame()
    {
        // Arrange
        var reader = CreateReader();
        var before = ReadTimestamps(reader, (1, KeySlice), (2, Slice), (3, Slice));

        // Act
        reader.AddGap();
        var after = ReadTimestamps(reader, (4, Slice), (5, KeySlice), (6, Slice), (7, Slice));

        // Assert
        Assert.Equal([1, 2], before);
        Assert.Equal([5, 6], after);
    }

    [Fact]
    public void WhenCompleteKeyFrameFollowsGap_ThenItIsReturned()
    {
        // Arrange
        var reader = CreateReader();
        ReadTimestamps(reader, (1, KeySlice), (2, Slice));

        // Act
        reader.AddGap();
        var after = ReadTimestamps(reader, (3, KeySlice), (4, Slice));

        // Assert
        Assert.Equal([3], after);
    }

    [Theory]
    [InlineData(7, false)]
    [InlineData(8, false)]
    [InlineData(7, true)]
    [InlineData(8, true)]
    public void WhenVideoHasSeveralParameterSets_ThenThrowsBeforeTheFirstKeyFrame(int unitType, bool isFirstDescribed)
    {
        // Arrange
        var units = H264Fixture.LoadPictures("ball-high.h264")[0];
        var parameterSet = units.Single(unit => (unit[0] & 0x1F) == unitType);
        var reader = isFirstDescribed ? new H264FrameReader(ParseFormat(units)) : CreateReader();
        reader.Add(parameterSet, 0);
        reader.Add(parameterSet, 0);

        // Act & Assert
        var exception = Assert.Throws<CameraException>(() => reader.Add([.. parameterSet, 1], 0));
        Assert.Contains("several formats", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenUnitsExceedLimit_ThenThrows(bool isAggregated)
    {
        // Arrange
        var reader = CreateReader();
        var units = Enumerable.Repeat(Slice, 1024).ToArray();
        foreach (var payload in isAggregated ? H264Fixture.PackAggregated(units) : units)
        {
            reader.Add(payload, 0);
        }

        // Act & Assert
        Assert.Throws<CameraException>(() => reader.Add(isAggregated ? [24, 0, 1, 0x41] : Slice, 0));
    }

    [Fact]
    public void WhenUnitsWithoutPictureDataExceedLimit_ThenThrows()
    {
        // Arrange
        var reader = CreateReader();
        byte[] information = [0x06, 5, 1];
        for (var index = 0; index < 1024; index++)
        {
            reader.Add(information, 0);
        }

        // Act & Assert
        Assert.Throws<CameraException>(() => reader.Add(information, 0));
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0x65 })]
    [InlineData(new byte[] { 0x7C })]
    public void WhenPayloadIsShort_ThenItIsIgnored(byte[] payload)
    {
        // Arrange
        var reader = CreateReader();
        reader.Add(KeySlice, 0);

        // Act
        var ignored = reader.Add(payload, 1);
        var picture = reader.Add(Slice, 2);

        // Assert
        Assert.Null(ignored);
        Assert.Equal([KeySlice], ToArrays(picture));
    }

    [Fact]
    public void WhenFormatComesInBand_ThenItIsRead()
    {
        // Arrange
        var reader = new H264FrameReader(null);

        // Act
        foreach (var unit in H264Fixture.LoadPictures("ball-high.h264")[0])
        {
            reader.Add(unit, 0);
        }

        // Assert
        Assert.Equal(640, reader.Format?.Width);
        Assert.Equal("avc1.640016", reader.Format?.Codec);
    }

    [Fact]
    public void WhenKeyFrameComesWithoutFormat_ThenItIsDropped()
    {
        // Arrange
        var reader = new H264FrameReader(null);
        reader.Add(KeySlice, 0);

        // Act
        var picture = reader.Add(Slice, 1);

        // Assert
        Assert.Null(picture);
    }

    [Fact]
    public void WhenFormatInVideoDiffersFromDescription_ThenTheOneInTheVideoIsUsed()
    {
        // Arrange
        var reader = CreateReader();

        // Act
        foreach (var unit in H264Fixture.LoadPictures("ball-high.h264")[0])
        {
            reader.Add(unit, 0);
        }

        var keyFrame = reader.Add(Slice, 1);

        // Assert
        Assert.NotNull(keyFrame);
        Assert.Equal((640, 360), (reader.Format?.Width, reader.Format?.Height));
    }

    [Theory]
    [InlineData(7)]
    [InlineData(8)]
    public void WhenFormatChangesAfterFirstKeyFrame_ThenThrows(int unitType)
    {
        // Arrange
        var units = H264Fixture.LoadPictures("ball-high.h264")[0];
        var parameterSet = units.Single(unit => (unit[0] & 0x1F) == unitType);
        var reader = new H264FrameReader(ParseFormat(units));
        foreach (var unit in units)
        {
            reader.Add(unit, 0);
        }

        // Completes the key frame and repeats an unchanged parameter set.
        var keyFrame = reader.Add(parameterSet, 1);

        // Act & Assert
        Assert.NotNull(keyFrame);
        Assert.Throws<CameraException>(() => reader.Add([.. parameterSet, 1], 1));
    }

    [Fact]
    public void WhenRandomBytesAreRead_ThenOnlyCameraExceptionIsThrown()
    {
        // Arrange
        var random = new Random(42);
        var reader = new H264FrameReader(null);
        var timestamp = 0u;
        var failures = 0;

        // Act
        for (var index = 0; index < 20_000; index++)
        {
            var payload = CreateRandomPayload(random);
            timestamp += (uint)(random.Next(8) == 0 ? 1 : 0);
            try
            {
                reader.Add(payload, timestamp);
            }
            catch (CameraException)
            {
                failures++;
                reader = new H264FrameReader(null);
            }
        }

        // Assert
        Assert.NotEqual(0, failures);
    }

    private static IEnumerable<byte[]> Pack(byte[][] units, string packing) => packing switch
    {
        "aggregated" => H264Fixture.PackAggregated(units),
        "fragmented" => H264Fixture.PackFragmented(units),
        _ => units
    };

    private static List<uint> ReadTimestamps(H264FrameReader reader, params (uint Timestamp, byte[] Payload)[] payloads) =>
        [.. payloads.Select(item => reader.Add(item.Payload, item.Timestamp)).OfType<H264Frame>().Select(frame => frame.Timestamp)];

    private static byte[] CreateRandomPayload(Random random)
    {
        byte[] headers = [0x67, 0x68, 0x65, 0x41, 0x78, 0x7C];
        var payload = new byte[random.Next(0, random.Next(10) == 0 ? 2000 : 40)];
        random.NextBytes(payload);

        // Mostly known unit types and profiles, so that the reader gets further than the first field.
        if (payload.Length > 1 && random.Next(4) != 0)
        {
            payload[0] = headers[random.Next(headers.Length)];
            if (payload[0] == 0x67)
            {
                payload[1] = random.Next(2) == 0 ? (byte)100 : (byte)66;
            }
        }

        return payload;
    }

    private static H264FrameReader CreateReader()
    {
        var sequenceParameterSet = new SequenceParameterSetBuilder().Build();
        return new H264FrameReader(H264Format.Parse(sequenceParameterSet, [0x68, 0xEB, 0xCC, 0xB2]));
    }

    private static H264Format ParseFormat(byte[][] units) =>
        H264Format.Parse(units.Single(unit => (unit[0] & 0x1F) == 7), units.Single(unit => (unit[0] & 0x1F) == 8));

    private static byte[][] ToArrays(H264Frame? frame) =>
        frame is null ? [] : frame.Slices.Select(slice => slice.ToArray()).ToArray();
}
