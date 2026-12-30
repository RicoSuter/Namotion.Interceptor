using System.Buffers;
using System.Buffers.Binary;
using System.Text;

namespace HomeBlaze.Cameras.Abstractions.Video;

/// <summary>
/// Writes fragmented MP4 (ISO/IEC 14496-12 and 14496-15) with one H.264 video track.
/// </summary>
public static class FragmentedMp4
{
    /// <summary>The time units per second.</summary>
    public const int TimeScale = 90000;

    private const int TrackId = 1;

    // CameraVideoView.razor.js reads the time and the flags of a fragment at their fixed places.
    private const int MovieFragmentSize = 100;

    /// <summary>
    /// Creates the initialization segment, which comes before all fragments.
    /// </summary>
    /// <param name="parameterSets">
    /// The sequence and picture parameter sets, with their header byte and without start codes, of 4:2:0 video with 8 bits.
    /// </param>
    /// <param name="width">The width of the picture in pixels.</param>
    /// <param name="height">The height of the picture in pixels.</param>
    /// <exception cref="ArgumentException">A sequence or a picture parameter set is missing.</exception>
    public static byte[] CreateHeader(IReadOnlyList<ReadOnlyMemory<byte>> parameterSets, int width, int height)
    {
        byte[] matrix = [.. UInt32(0x10000), .. new byte[12], .. UInt32(0x10000), .. new byte[12], .. UInt32(0x40000000)];

        var videoSampleEntry = Box("avc1",
            new byte[6], UInt16(1), // Data reference index
            new byte[16], UInt16(width), UInt16(height),
            UInt32(0x480000), UInt32(0x480000), // 72 dots per inch
            new byte[4], UInt16(1), // Frames per sample
            new byte[32], UInt16(24), UInt16(0xFFFF), // Name, depth
            CreateDecoderConfiguration(parameterSets));

        var sampleTable = Box("stbl",
            Box("stsd", new byte[4], UInt32(1), videoSampleEntry),
            Box("stts", new byte[8]),
            Box("stsc", new byte[8]),
            Box("stsz", new byte[12]),
            Box("stco", new byte[8]));

        var media = Box("mdia",
            Box("mdhd", new byte[12], UInt32(TimeScale), new byte[4], UInt16(0x55C4), new byte[2]), // Undetermined language
            Box("hdlr", new byte[8], "vide"u8.ToArray(), new byte[13]),
            Box("minf",
                Box("vmhd", UInt32(1), new byte[8]),
                Box("dinf", Box("dref", new byte[4], UInt32(1), Box("url ", UInt32(1)))),
                sampleTable));

        var track = Box("trak",
            Box("tkhd", UInt32(3), new byte[8], UInt32(TrackId), new byte[24], matrix, UInt32(width << 16), UInt32(height << 16)),
            media);

        var movie = Box("moov",
            Box("mvhd", new byte[12], UInt32(TimeScale), new byte[4], UInt32(0x10000), UInt16(0x100), new byte[10], matrix, new byte[24], UInt32(TrackId + 1)),
            track,
            Box("mvex", Box("trex", new byte[4], UInt32(TrackId), UInt32(1), new byte[12])));

        return [.. Box("ftyp", "iso5"u8.ToArray(), UInt32(512), "iso5iso6mp41"u8.ToArray()), .. movie];
    }

    /// <summary>
    /// Writes a media segment with one picture.
    /// </summary>
    /// <param name="destination">Gets the segment in one step.</param>
    /// <param name="sequenceNumber">The number of the fragment, which increases.</param>
    /// <param name="decodeTime">The sum of the durations before, in time units.</param>
    /// <param name="duration">How long the picture is shown, in time units.</param>
    /// <param name="units">The slices of the picture without start codes.</param>
    /// <param name="isKeyFrame">Whether the picture can be decoded without the ones before.</param>
    public static void WriteFragment(
        IBufferWriter<byte> destination, int sequenceNumber, long decodeTime, int duration, IReadOnlyList<ReadOnlyMemory<byte>> units, bool isKeyFrame)
    {
        var sampleSize = 0;
        foreach (var unit in units)
        {
            sampleSize += 4 + unit.Length;
        }

        // Reused memory is not cleared, so every byte has to be written.
        var size = MovieFragmentSize + 8 + sampleSize;
        var rest = destination.GetSpan(size);

        WriteBoxStart(ref rest, MovieFragmentSize, "moof"u8);
        WriteBoxStart(ref rest, 16, "mfhd"u8);
        Write(ref rest, 0);
        Write(ref rest, sequenceNumber);
        WriteBoxStart(ref rest, 76, "traf"u8);
        WriteBoxStart(ref rest, 16, "tfhd"u8);
        Write(ref rest, 0x020000); // Offsets count from the moof box
        Write(ref rest, TrackId);
        WriteBoxStart(ref rest, 20, "tfdt"u8);
        Write(ref rest, 0x01000000); // Version 1, a 64 bit time
        Write(ref rest, (int)(decodeTime >> 32));
        Write(ref rest, (int)decodeTime);
        WriteBoxStart(ref rest, 32, "trun"u8);
        Write(ref rest, 0x000701); // Data offset, and duration, size and flags of each sample
        Write(ref rest, 1);
        Write(ref rest, MovieFragmentSize + 8);
        Write(ref rest, duration);
        Write(ref rest, sampleSize);
        Write(ref rest, isKeyFrame ? 0x02000000 : 0x01010000);

        WriteBoxStart(ref rest, 8 + sampleSize, "mdat"u8);
        foreach (var unit in units)
        {
            Write(ref rest, unit.Length);
            unit.Span.CopyTo(rest);
            rest = rest[unit.Length..];
        }

        destination.Advance(size);
    }

    private static byte[] CreateDecoderConfiguration(IReadOnlyList<ReadOnlyMemory<byte>> parameterSets)
    {
        var sequenceParameterSets = parameterSets.Where(set => (set.Span[0] & 0x1F) == 7).ToArray();
        var pictureParameterSets = parameterSets.Where(set => (set.Span[0] & 0x1F) == 8).ToArray();
        if (sequenceParameterSets.Length == 0 || pictureParameterSets.Length == 0)
        {
            throw new ArgumentException("H.264 needs a sequence and a picture parameter set.", nameof(parameterSets));
        }

        var profile = sequenceParameterSets[0].Span[1];

        return Box("avcC",
        [
            [1], sequenceParameterSets[0].Slice(1, 3).ToArray(),
            [0xFF, (byte)(0xE0 | sequenceParameterSets.Length)], // Unit lengths of 4 bytes
            .. sequenceParameterSets.SelectMany(LengthPrefixed),
            [(byte)pictureParameterSets.Length],
            .. pictureParameterSets.SelectMany(LengthPrefixed),
            // All but the baseline, main and extended profile add the chroma format 4:2:0, both bit depths of 8 and no extensions.
            profile is 66 or 77 or 88 ? [] : [0xFD, 0xF8, 0xF8, 0]
        ]);
    }

    private static byte[][] LengthPrefixed(ReadOnlyMemory<byte> unit) => [UInt16(unit.Length), unit.ToArray()];

    private static byte[] Box(string type, params byte[][] parts) =>
        [.. UInt32(8 + parts.Sum(part => part.Length)), .. Encoding.ASCII.GetBytes(type), .. parts.SelectMany(part => part)];

    private static byte[] UInt32(int value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        return bytes;
    }

    private static byte[] UInt16(int value)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, (ushort)value);
        return bytes;
    }

    private static void Write(ref Span<byte> destination, int value)
    {
        BinaryPrimitives.WriteInt32BigEndian(destination, value);
        destination = destination[4..];
    }

    private static void WriteBoxStart(ref Span<byte> destination, int size, ReadOnlySpan<byte> type)
    {
        Write(ref destination, size);
        type.CopyTo(destination);
        destination = destination[4..];
    }
}
