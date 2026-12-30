namespace Namotion.Devices.RtspCameras.H264;

/// <summary>
/// The parameter sets of an H.264 video, the size of its visible pictures and its codec string of RFC 6381, such as
/// "avc1.4d0032".
/// </summary>
internal sealed record H264Format(byte[] SequenceParameterSet, byte[] PictureParameterSet, int Width, int Height, string Codec)
{
    internal const int MaximumCodedPixels = 16 * 1024 * 1024;
    private const int MaximumCodedSide = 16384; // MP4 stores a side in 16 bits
    private const int MaximumParameterSetBytes = 1024; // MP4 stores the length in 16 bits, and the loops of the parser end only with the data

    // The decoder reads the parameter set again, so a profile that is unknown here could give it another picture size.
    private static readonly int[] ProfilesWithoutPixelFormat = [66, 77, 88];
    private static readonly int[] ProfilesWithPixelFormat = [100, 110, 122, 244, 44, 83, 86, 118, 128];

    /// <summary>
    /// Reads the format from the parameter sets, both with their header byte and without start code.
    /// Throws <see cref="CameraException"/> when they are damaged or incomplete, when one is longer than 1024 bytes, or when
    /// they describe video that has an unsupported profile, is not 4:2:0 with 8 bits, has no visible picture or has a coded
    /// size above 16 megapixels or a coded side above 16384.
    /// </summary>
    public static H264Format Parse(byte[] sequenceParameterSet, byte[] pictureParameterSet)
    {
        if (!IsUnit(sequenceParameterSet, 7) || !IsUnit(pictureParameterSet, 8))
        {
            throw new CameraException("The video description of the camera is damaged.");
        }

        if (sequenceParameterSet.Length > MaximumParameterSetBytes || pictureParameterSet.Length > MaximumParameterSetBytes)
        {
            throw new CameraException("The video description of the camera is longer than supported.");
        }

        var reader = new BitReader(sequenceParameterSet);
        var profile = reader.ReadBits(8);
        reader.ReadBits(16); // Constraint flags and level
        reader.ReadUnsigned(); // Identifier

        if (ProfilesWithPixelFormat.Contains(profile))
        {
            SkipPixelFormat(reader);
        }
        else if (!ProfilesWithoutPixelFormat.Contains(profile))
        {
            throw new CameraException("The camera sends an H.264 profile that is not supported.");
        }

        reader.ReadUnsigned(); // Frame number length
        SkipPictureOrderCount(reader);
        reader.ReadUnsigned(); // Reference frames
        reader.ReadFlag(); // Gaps in frame numbers

        var (width, height) = ReadSize(reader);
        var codec = $"avc1.{sequenceParameterSet[1]:x2}{sequenceParameterSet[2]:x2}{sequenceParameterSet[3]:x2}";
        return new H264Format(sequenceParameterSet, pictureParameterSet, width, height, codec);
    }

    private static bool IsUnit(byte[] unit, int type) =>
        unit.Length > 0 && (unit[0] & 0x1F) == type;

    private static void SkipPixelFormat(BitReader reader)
    {
        var chromaFormat = reader.ReadUnsigned();
        var extraLumaBits = reader.ReadUnsigned();

        // 4:4:4 has one more field in between, but it is rejected either way.
        if (chromaFormat != 1 || extraLumaBits != 0 || reader.ReadUnsigned() != 0)
        {
            throw new CameraException("The camera sends a pixel format that is not supported, only 4:2:0 with 8 bits is.");
        }

        reader.ReadFlag(); // Transform bypass
        if (reader.ReadFlag())
        {
            SkipScalingMatrix(reader);
        }
    }

    private static void SkipScalingMatrix(BitReader reader)
    {
        for (var list = 0; list < 8; list++)
        {
            if (reader.ReadFlag())
            {
                SkipScalingList(reader, list < 6 ? 16 : 64);
            }
        }
    }

    private static void SkipScalingList(BitReader reader, int size)
    {
        var scale = 8;
        for (var index = 0; index < size; index++)
        {
            // A scale of zero ends the list, the remaining values repeat the last one.
            scale = (scale + reader.ReadSigned()) & 0xFF;
            if (scale == 0)
            {
                return;
            }
        }
    }

    private static void SkipPictureOrderCount(BitReader reader)
    {
        var type = reader.ReadUnsigned();
        if (type == 0)
        {
            reader.ReadUnsigned();
        }
        else if (type == 1)
        {
            reader.ReadFlag();
            reader.ReadSigned();
            reader.ReadSigned();
            for (var remaining = reader.ReadUnsigned(); remaining > 0; remaining--)
            {
                reader.ReadSigned();
            }
        }
    }

    /// <summary>The visible size, after checking the size before cropping, which is the one that is decoded.</summary>
    private static (int Width, int Height) ReadSize(BitReader reader)
    {
        var codedWidth = (reader.ReadUnsigned() + 1) * 16;
        var codedHeight = (reader.ReadUnsigned() + 1) * 16;
        var cropUnit = 2;
        if (!reader.ReadFlag())
        {
            // Interlaced, the height is that of one field.
            codedHeight *= 2;
            cropUnit = 4;
            reader.ReadFlag();
        }

        reader.ReadFlag(); // Direct 8x8 inference
        var (width, height) = (codedWidth, codedHeight);
        if (reader.ReadFlag())
        {
            width -= 2 * (reader.ReadUnsigned() + reader.ReadUnsigned());
            height -= cropUnit * (reader.ReadUnsigned() + reader.ReadUnsigned());
        }

        var isDecodable = codedWidth <= MaximumCodedSide && codedHeight <= MaximumCodedSide && codedWidth * codedHeight <= MaximumCodedPixels;
        if (!isDecodable || width <= 0 || height <= 0)
        {
            throw new CameraException("The camera reports an unusable picture size.");
        }

        return (width, height);
    }
}
