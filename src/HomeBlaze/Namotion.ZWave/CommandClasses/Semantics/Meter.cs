using System.Collections.Immutable;

namespace Namotion.ZWave.CommandClasses;

public sealed partial record MeterReport
{
    private const int ExtendedScale = 7;

    /// <summary>Gets the reading, or null when its size is not 1 to 4 bytes.</summary>
    public decimal? Value => ZWaveNumber.Decode(MeterValue.Span, Precision);

    /// <summary>Gets the previous reading, or null when the report has none.</summary>
    public decimal? PreviousValue => PreviousMeterValue is { } previous ? ZWaveNumber.Decode(previous.Span, Precision) : null;

    /// <summary>Gets the scale: 0 to 6 from the scale bits, or 7 plus Scale 2 when the bits are 7 (version 4 and later).</summary>
    public int Scale
    {
        get
        {
            var scale = (ScaleBit2 ? 4 : 0) | ScaleBits10;
            return scale == ExtendedScale ? ExtendedScale + (Scale2 ?? 0) : scale;
        }
    }

    /// <summary>Gets the scale with its unit, or null when the meter type or scale is unknown.</summary>
    public ZWaveScale? ScaleDefinition => ZWaveMeterTypes.Get((byte)MeterType)?.GetScale(Scale);
}

public sealed partial record MeterSupportedReport
{
    private const int FirstExtendedScale = 7;

    /// <summary>Gets the supported scales: 0 to 6 from Scale Supported 0 and, with M.S.T, 7 and later from Scale Supported.</summary>
    public ImmutableArray<int> GetSupportedScales()
    {
        var scales = ZWaveBitMask.GetSetBits([ScaleSupported0], 0);
        return MST && ScaleSupported is { } more ? scales.AddRange(ZWaveBitMask.GetSetBits(more.Span, FirstExtendedScale)) : scales;
    }
}
