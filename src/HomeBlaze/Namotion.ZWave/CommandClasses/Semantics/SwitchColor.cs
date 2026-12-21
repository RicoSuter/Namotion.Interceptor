using System.Collections.Immutable;

namespace Namotion.ZWave.CommandClasses;

public sealed partial record SwitchColorSupportedReport
{
    /// <summary>
    /// Gets the supported color components, the values of <see cref="SwitchColorGet.ColorComponentId"/>: bit n of the
    /// first mask byte is component n, bit n of the second one component 8 + n; components 9 to 15 have no member of the
    /// enum.
    /// </summary>
    public ImmutableArray<SwitchColorColorComponentId> GetSupportedColorComponents()
        => [.. ZWaveBitMask.GetSetBits([(byte)(ColorComponentMask >> 8), (byte)ColorComponentMask], 0).Select(component => (SwitchColorColorComponentId)component)];
}
