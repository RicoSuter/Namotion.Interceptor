using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Devices.Energy;
using Namotion.Devices.ZWave.Mapping;
using Namotion.Interceptor.Attributes;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave;

/// <summary>
/// The battery of a node. A level report sets the level and the low flag (at most <see cref="IBatteryState.LowBatteryLevel"/>);
/// the low battery warning (0xFF) sets the flag and leaves the level null.
/// </summary>
[InterceptorSubject]
public partial class ZWaveBattery : ZWaveComponent, IBatteryState, ITitleProvider, IIconProvider
{
    internal ZWaveBattery(ZWaveDevice device, ZWaveComponentKey key, ZWaveCommandClassId source)
        : base(device, key, source)
    {
        BatteryLevel = null;
        IsBatteryLow = null;
    }

    /// <inheritdoc />
    [State]
    public partial decimal? BatteryLevel { get; internal set; }

    /// <inheritdoc />
    [State(IsDiscrete = true)]
    public partial bool? IsBatteryLow { get; internal set; }

    /// <inheritdoc />
    [Derived]
    public string? Title => "Battery";

    /// <inheritdoc />
    [Derived]
    public string IconName => IsBatteryLow == true ? "BatteryAlert" : "BatteryFull";

    /// <inheritdoc />
    [Derived]
    public string? IconColor => IsBatteryLow == true ? "Error" : null;

    internal void Apply(BatteryReport report, DateTimeOffset timestamp)
    {
        if (report.IsLow)
        {
            BatteryLevel = null;
            IsBatteryLow = true;
        }
        else if (report.Level is { } level)
        {
            var fraction = ZWaveValueConversion.PercentToFraction(level);
            BatteryLevel = fraction;
            IsBatteryLow = fraction <= IBatteryState.LowBatteryLevel;
        }

        LastUpdated = timestamp;
    }
}
