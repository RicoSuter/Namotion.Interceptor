using System.Collections.Immutable;

namespace Namotion.ZWave.CommandClasses;

public sealed partial record SensorAlarmSupportedReport
{
    /// <summary>Gets the supported sensor types, the values of <see cref="SensorAlarmGet.SensorType"/>, starting with 0 (general purpose).</summary>
    public ImmutableArray<byte> GetSupportedSensorTypes()
        => [.. ZWaveBitMask.GetSetBits(BitMask.Span, 0).Select(type => (byte)type)];
}
