namespace Namotion.ZWave.Diagnostics;

/// <summary>
/// The data rate of a route.
/// </summary>
public enum ZWaveRouteSpeed : byte
{
    /// <summary>9.6 kbit/s.</summary>
    Speed9600 = 1,

    /// <summary>40 kbit/s.</summary>
    Speed40K = 2,

    /// <summary>100 kbit/s.</summary>
    Speed100K = 3
}
