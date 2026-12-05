using System.Collections.Immutable;

namespace Namotion.ZWave.CommandClasses;

public sealed partial record HumidityControlSetpointReport
{
    // The humidity scales of Humidity Control Setpoint, named as the scale enum names them.
    private static readonly ImmutableArray<ZWaveScale> Scales = [new(0, "Percentage", "%"), new(1, "Absolute", "g/m³")];

    /// <summary>Gets the scale with its unit, or null when the scale is unknown.</summary>
    public ZWaveScale? ScaleDefinition => ZWaveScale.Find(Scales, (int)Scale);
}

public sealed partial record HumidityControlSetpointSupportedReport
{
    private const int MaximumSetpointType = 15;

    /// <summary>
    /// Gets the supported setpoint types, where bit n is type n and bit 0 is not allocated; types above 15, which a Get
    /// cannot name, are left out.
    /// </summary>
    public ImmutableArray<HumidityControlSetpointSetpointType> GetSupportedSetpointTypes()
        => [.. ZWaveBitMask.GetSetBits(BitMask.Span, 0).Where(type => type is > 0 and <= MaximumSetpointType).Select(type => (HumidityControlSetpointSetpointType)type)];
}
