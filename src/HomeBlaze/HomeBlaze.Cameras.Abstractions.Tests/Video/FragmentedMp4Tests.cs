using System.Buffers;
using System.Buffers.Binary;
using System.Text;
using HomeBlaze.Cameras.Abstractions.Video;

namespace HomeBlaze.Cameras.Abstractions.Tests.Video;

public class FragmentedMp4Tests
{
    [Theory]
    [InlineData((byte)100, new byte[] { 0xFD, 0xF8, 0xF8, 0 })]
    [InlineData((byte)66, new byte[0])]
    public void WhenHeaderIsCreated_ThenItHasDecoderConfigurationForTheProfile(byte profile, byte[] chromaFields)
    {
        // Arrange
        byte[] sequenceParameterSet = [0x67, profile, 0x00, 0x1F, 0xAA];
        byte[] pictureParameterSet = [0x68, 0xBB, 0xCC];

        // Act
        var header = FragmentedMp4.CreateHeader([sequenceParameterSet, pictureParameterSet], 640, 360);

        // Assert
        var fileTypeSize = BinaryPrimitives.ReadInt32BigEndian(header);
        Assert.Equal("ftyp", Encoding.ASCII.GetString(header, 4, 4));
        Assert.Equal("moov", Encoding.ASCII.GetString(header, fileTypeSize + 4, 4));
        Assert.Equal(header.Length - fileTypeSize, BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(fileTypeSize)));

        byte[] expected = [1, profile, 0x00, 0x1F, 0xFF, 0xE1, 0, 5, .. sequenceParameterSet, 1, 0, 3, .. pictureParameterSet, .. chromaFields];
        var start = header.AsSpan().IndexOf("avcC"u8) + 4;
        var size = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(start - 8)) - 8;
        Assert.Equal(expected, header.AsSpan(start, size).ToArray());
    }

    [Theory]
    [InlineData((byte)0x67)]
    [InlineData((byte)0x68)]
    public void WhenParameterSetIsMissing_ThenThrows(byte onlyHeader)
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => FragmentedMp4.CreateHeader([new byte[] { onlyHeader, 0x4D, 0x00, 0x32 }], 640, 360));
    }

    [Theory]
    [InlineData(true, (byte)0x02, (byte)0x00)]
    [InlineData(false, (byte)0x01, (byte)0x01)]
    public void WhenFragmentIsWrittenIntoUsedMemory_ThenTimesSizeAndFlagsAreWritten(bool isKeyFrame, byte dependency, byte nonSync)
    {
        // Arrange
        ReadOnlyMemory<byte>[] units = [new byte[] { 0x65, 0x11 }, new byte[] { 0x65, 0x22, 0x33 }];
        var fragment = new ArrayBufferWriter<byte>();
        fragment.Write([.. Enumerable.Repeat((byte)0xFF, 200)]);
        fragment.ResetWrittenCount();

        // Act
        FragmentedMp4.WriteFragment(fragment, 7, 0x1_0000_0002, 6000, units, isKeyFrame);

        // Assert
        byte[] expected =
        [
            0, 0, 0, 100, .. "moof"u8,
            0, 0, 0, 16, .. "mfhd"u8, 0, 0, 0, 0, 0, 0, 0, 7,
            0, 0, 0, 76, .. "traf"u8,
            0, 0, 0, 16, .. "tfhd"u8, 0, 2, 0, 0, 0, 0, 0, 1,
            0, 0, 0, 20, .. "tfdt"u8, 1, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 2,
            0, 0, 0, 32, .. "trun"u8, 0, 0, 7, 1, 0, 0, 0, 1, 0, 0, 0, 108, 0, 0, 0x17, 0x70, 0, 0, 0, 13, dependency, nonSync, 0, 0,
            0, 0, 0, 21, .. "mdat"u8, 0, 0, 0, 2, 0x65, 0x11, 0, 0, 0, 3, 0x65, 0x22, 0x33
        ];
        Assert.Equal(expected, fragment.WrittenSpan.ToArray());
    }
}
