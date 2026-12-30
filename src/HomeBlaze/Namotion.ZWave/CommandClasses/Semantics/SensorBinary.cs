using System.Collections.Immutable;

namespace Namotion.ZWave.CommandClasses;

public sealed partial record SensorBinarySupportedSensorReport
{
    /// <summary>Gets the supported sensor types, the values of <see cref="SensorBinaryGet.SensorType"/>, without the reserved type 0; bits beyond type 255 are left out.</summary>
    public ImmutableArray<byte> GetSupportedSensorTypes()
        => [.. ZWaveBitMask.GetSetBits(BitMask.Span, 0).Where(type => type is > 0 and <= byte.MaxValue).Select(type => (byte)type)];
}
