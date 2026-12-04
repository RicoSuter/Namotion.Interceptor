using System.Collections.Immutable;

namespace Namotion.ZWave.CommandClasses;

public sealed partial record SensorAlarmSupportedReport
{
    /// <summary>Gets the supported sensor types, the values of <see cref="SensorAlarmGet.SensorType"/>, starting with 0 (general purpose); bits beyond type 255 are left out.</summary>
    public ImmutableArray<byte> GetSupportedSensorTypes()
        => [.. ZWaveBitMask.GetSetBits(BitMask.Span, 0).Where(type => type <= byte.MaxValue).Select(type => (byte)type)];
}
