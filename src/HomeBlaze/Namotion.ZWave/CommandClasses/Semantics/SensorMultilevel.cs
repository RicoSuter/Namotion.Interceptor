using System.Collections.Immutable;

namespace Namotion.ZWave.CommandClasses;

public sealed partial record SensorMultilevelReport
{
    /// <summary>Gets the reading, or null when its size is not 1 to 4 bytes.</summary>
    public decimal? Value => ZWaveNumber.Decode(SensorValue.Span, Precision);

    /// <summary>Gets the scale with its unit, or null when the sensor type or scale is unknown.</summary>
    public ZWaveScale? ScaleDefinition => ZWaveSensorTypes.Get((byte)SensorType)?.GetScale(Scale);
}

public sealed partial record SensorMultilevelSupportedSensorReport
{
    /// <summary>Gets the supported sensor types; bits beyond type 255 are left out.</summary>
    public ImmutableArray<SensorMultilevelSensorType> GetSupportedSensorTypes()
        => [.. ZWaveBitMask.GetSetBits(BitMask.Span, 1).Where(type => type <= byte.MaxValue).Select(type => (SensorMultilevelSensorType)type)];
}

public sealed partial record SensorMultilevelSupportedScaleReport
{
    /// <summary>Gets the supported scales of the sensor type.</summary>
    public ImmutableArray<byte> GetSupportedScales() => [.. ZWaveBitMask.GetSetBits([ScaleBitMask], 0).Select(scale => (byte)scale)];
}
