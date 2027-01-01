using Namotion.Devices.RtspCameras.H264;
using Namotion.Devices.RtspCameras.Tests.Testing;

namespace Namotion.Devices.RtspCameras.Tests.H264;

public class H264FormatTests
{
    private static readonly byte[] PictureParameterSet = [0x68, 0xEB, 0xCC, 0xB2];

    [Theory]
    [InlineData("ball-baseline.h264", "avc1.42c016")]
    [InlineData("ball-high.h264", "avc1.640016")]
    public void WhenFixtureIsParsed_ThenSizeAndCodecAreRead(string fixture, string codec)
    {
        // Arrange
        var units = H264Fixture.LoadPictures(fixture)[0];
        var sequenceParameterSet = units.Single(unit => (unit[0] & 0x1F) == 7);
        var pictureParameterSet = units.Single(unit => (unit[0] & 0x1F) == 8);

        // Act
        var format = H264Format.Parse(sequenceParameterSet, pictureParameterSet);

        // Assert
        Assert.Equal((640, 360), (format.Width, format.Height));
        Assert.Equal(codec, format.Codec);
        Assert.Equal(sequenceParameterSet, format.SequenceParameterSet);
        Assert.Equal(pictureParameterSet, format.PictureParameterSet);
    }

    [Theory]
    [InlineData(100u, false, 0u)]
    [InlineData(100u, true, 1u)]
    [InlineData(66u, false, 2u)]
    [InlineData(77u, false, 0u)]
    [InlineData(88u, false, 0u)]
    public void WhenPictureIsCropped_ThenCroppedAndCodedSizeAreRead(uint profile, bool hasScalingMatrix, uint pictureOrderCountType)
    {
        // Arrange
        var sequenceParameterSet = new SequenceParameterSetBuilder
        {
            Profile = profile,
            HasScalingMatrix = hasScalingMatrix,
            PictureOrderCountType = pictureOrderCountType,
            CropBottom = 4
        }.Build();

        // Act
        var format = H264Format.Parse(sequenceParameterSet, PictureParameterSet);

        // Assert
        Assert.Equal((1920, 1080), (format.Width, format.Height));
    }

    [Fact]
    public void WhenSizeFollowsEmulationPreventionByte_ThenItIsRead()
    {
        // Arrange
        var sequenceParameterSet = new H264BitWriter()
            .WriteBits(8, 66).WriteBits(8, 0).WriteBits(8, 0) // Profile, constraints and level
            .WriteUnsigned(63).WriteUnsigned(0).WriteUnsigned(2) // An identifier that starts with zero bits
            .WriteUnsigned(1).WriteFlag(false)
            .WriteUnsigned(39).WriteUnsigned(22).WriteFlag(true)
            .WriteFlag(true).WriteFlag(false).WriteFlag(false)
            .ToUnit(0x67);

        // Act
        var format = H264Format.Parse(sequenceParameterSet, PictureParameterSet);

        // Assert
        Assert.Contains("00-00-03", BitConverter.ToString(sequenceParameterSet));
        Assert.Equal((640, 368), (format.Width, format.Height));
    }

    [Fact]
    public void WhenPictureIsInterlaced_ThenHeightCountsBothFields()
    {
        // Arrange
        var sequenceParameterSet = new SequenceParameterSetBuilder { HeightInMapUnits = 34, IsInterlaced = true, CropBottom = 2 }.Build();

        // Act
        var format = H264Format.Parse(sequenceParameterSet, PictureParameterSet);

        // Assert
        Assert.Equal(1080, format.Height);
    }

    [Fact]
    public void WhenCodedSizeIsSixteenMegapixels_ThenItIsAccepted()
    {
        // Arrange
        var sequenceParameterSet = new SequenceParameterSetBuilder { WidthInMacroblocks = 256, HeightInMapUnits = 256 }.Build();

        // Act
        var format = H264Format.Parse(sequenceParameterSet, PictureParameterSet);

        // Assert
        Assert.Equal((4096, 4096), (format.Width, format.Height));
    }

    [Theory]
    [InlineData(257u, 256u)]
    [InlineData(65536u, 65536u)]
    public void WhenCodedSizeIsAboveSixteenMegapixels_ThenThrows(uint widthInMacroblocks, uint heightInMapUnits)
    {
        // Arrange
        var sequenceParameterSet = new SequenceParameterSetBuilder
        {
            WidthInMacroblocks = widthInMacroblocks,
            HeightInMapUnits = heightInMapUnits,
            CropRight = 8
        }.Build();

        // Act & Assert
        Assert.Throws<CameraException>(() => H264Format.Parse(sequenceParameterSet, PictureParameterSet));
    }

    [Theory]
    [InlineData(65536u, 1u)]
    [InlineData(1u, 65536u)]
    [InlineData(1025u, 1u)]
    public void WhenCodedSideIsAboveLimit_ThenThrows(uint widthInMacroblocks, uint heightInMapUnits)
    {
        // Arrange
        var sequenceParameterSet = new SequenceParameterSetBuilder
        {
            WidthInMacroblocks = widthInMacroblocks,
            HeightInMapUnits = heightInMapUnits
        }.Build();

        // Act & Assert
        Assert.Throws<CameraException>(() => H264Format.Parse(sequenceParameterSet, PictureParameterSet));
    }

    [Theory]
    [InlineData(0u, 0u, 0u)]
    [InlineData(2u, 0u, 0u)]
    [InlineData(3u, 0u, 0u)]
    [InlineData(1u, 2u, 0u)]
    [InlineData(1u, 0u, 2u)]
    public void WhenPixelFormatIsNotSupported_ThenThrows(uint chromaFormat, uint extraLumaBits, uint extraChromaBits)
    {
        // Arrange
        var sequenceParameterSet = new SequenceParameterSetBuilder
        {
            ChromaFormat = chromaFormat,
            ExtraLumaBits = extraLumaBits,
            ExtraChromaBits = extraChromaBits
        }.Build();

        // Act & Assert
        Assert.Throws<CameraException>(() => H264Format.Parse(sequenceParameterSet, PictureParameterSet));
    }

    [Theory]
    [InlineData(134u)]
    [InlineData(135u)]
    [InlineData(138u)]
    [InlineData(139u)]
    [InlineData(255u)]
    public void WhenProfileIsNotSupported_ThenThrows(uint profile)
    {
        // Arrange
        var sequenceParameterSet = new SequenceParameterSetBuilder { Profile = profile }.Build();

        // Act & Assert
        var exception = Assert.Throws<CameraException>(() => H264Format.Parse(sequenceParameterSet, PictureParameterSet));
        Assert.Equal("The camera sends an H.264 profile that is not supported.", exception.Message);
    }

    [Fact]
    public void WhenCroppingRemovesThePicture_ThenThrows()
    {
        // Arrange
        var sequenceParameterSet = new SequenceParameterSetBuilder { CropRight = 960 }.Build();

        // Act & Assert
        Assert.Throws<CameraException>(() => H264Format.Parse(sequenceParameterSet, PictureParameterSet));
    }

    [Fact]
    public void WhenSequenceParameterSetIsCut_ThenThrows()
    {
        // Arrange
        var complete = new SequenceParameterSetBuilder { CropBottom = 4 }.Build();

        // Act & Assert
        for (var length = 0; length < complete.Length - 1; length++)
        {
            Assert.Throws<CameraException>(() => H264Format.Parse(complete[..length], PictureParameterSet));
        }
    }

    [Fact]
    public void WhenParameterSetsAreUnusable_ThenThrows()
    {
        // Arrange
        var sequenceParameterSet = new SequenceParameterSetBuilder().Build();

        // Act & Assert
        Assert.Throws<CameraException>(() => H264Format.Parse([0x68, .. sequenceParameterSet[1..]], PictureParameterSet));
        Assert.Throws<CameraException>(() => H264Format.Parse(sequenceParameterSet, sequenceParameterSet));
        Assert.Throws<CameraException>(() => H264Format.Parse(sequenceParameterSet, []));
    }

    [Fact]
    public void WhenParameterSetIsAboveLimit_ThenThrows()
    {
        // Arrange
        var sequenceParameterSet = new SequenceParameterSetBuilder().Build();
        byte[] longest = [.. sequenceParameterSet, .. new byte[1024 - sequenceParameterSet.Length]];

        // Act
        var format = H264Format.Parse(longest, PictureParameterSet);

        // Assert
        Assert.Equal(1920, format.Width);
        Assert.All(new[] { ([.. longest, 0], PictureParameterSet), (sequenceParameterSet, (byte[])[0x68, .. new byte[1024]]) }, units =>
        {
            var exception = Assert.Throws<CameraException>(() => H264Format.Parse(units.Item1, units.Item2));
            Assert.Equal("The video description of the camera is longer than supported.", exception.Message);
        });
    }
}
