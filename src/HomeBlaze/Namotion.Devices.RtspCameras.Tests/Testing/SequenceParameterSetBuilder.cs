namespace Namotion.Devices.RtspCameras.Tests.Testing;

/// <summary>Builds a sequence parameter set with the fields that matter for the image size.</summary>
public sealed class SequenceParameterSetBuilder
{
    public uint Profile { get; init; } = 100;
    public uint ChromaFormat { get; init; } = 1;
    public uint ExtraLumaBits { get; init; }
    public uint ExtraChromaBits { get; init; }
    public bool HasScalingMatrix { get; init; }
    public uint PictureOrderCountType { get; init; }
    public uint WidthInMacroblocks { get; init; } = 120;
    public uint HeightInMapUnits { get; init; } = 68;
    public bool IsInterlaced { get; init; }
    public uint CropRight { get; init; }
    public uint CropBottom { get; init; }

    public byte[] Build()
    {
        var writer = new H264BitWriter().WriteBits(8, Profile).WriteBits(8, 0).WriteBits(8, 40).WriteUnsigned(0);
        if (Profile >= 100)
        {
            writer.WriteUnsigned(ChromaFormat);
            if (ChromaFormat == 3)
            {
                writer.WriteFlag(false);
            }

            writer.WriteUnsigned(ExtraLumaBits).WriteUnsigned(ExtraChromaBits).WriteFlag(false).WriteFlag(HasScalingMatrix);
            if (HasScalingMatrix)
            {
                // One list that ends early, five absent ones, one with all 64 values, one absent.
                writer.WriteFlag(true).WriteSigned(-8);
                writer.WriteBits(5, 0);
                writer.WriteFlag(true);
                for (var index = 0; index < 64; index++)
                {
                    writer.WriteSigned(1);
                }

                writer.WriteFlag(false);
            }
        }

        writer.WriteUnsigned(0).WriteUnsigned(PictureOrderCountType);
        WritePictureOrderCount(writer);

        writer.WriteUnsigned(1).WriteFlag(false)
            .WriteUnsigned(WidthInMacroblocks - 1).WriteUnsigned(HeightInMapUnits - 1)
            .WriteFlag(!IsInterlaced);
        if (IsInterlaced)
        {
            writer.WriteFlag(false);
        }

        var isCropped = CropRight != 0 || CropBottom != 0;
        writer.WriteFlag(true).WriteFlag(isCropped);
        if (isCropped)
        {
            writer.WriteUnsigned(0).WriteUnsigned(CropRight).WriteUnsigned(0).WriteUnsigned(CropBottom);
        }

        return writer.WriteFlag(false).ToUnit(0x67);
    }

    private void WritePictureOrderCount(H264BitWriter writer)
    {
        if (PictureOrderCountType == 0)
        {
            writer.WriteUnsigned(0);
        }
        else if (PictureOrderCountType == 1)
        {
            writer.WriteFlag(false).WriteSigned(-3).WriteSigned(5).WriteUnsigned(2).WriteSigned(1).WriteSigned(-1);
        }
    }
}
