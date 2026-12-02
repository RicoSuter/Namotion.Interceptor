using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Devices;
using HomeBlaze.Abstractions.Devices.Light;
using Namotion.Devices.ZWave.Mapping;
using Namotion.Interceptor.Attributes;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave;

/// <summary>A dimmer of an endpoint: Multilevel Switch on a device that drives no motor, or Basic on a multilevel switch device.</summary>
[InterceptorSubject]
public partial class ZWaveDimmer : ZWaveComponent, ISwitchDevice, IBrightnessController, IBrightnessState, ITitleProvider, IIconProvider
{
    internal ZWaveDimmer(ZWaveDevice device, ZWaveComponentKey key, ZWaveCommandClassId source)
        : base(device, key, source)
    {
        IsOn = null;
        Brightness = null;
    }

    /// <inheritdoc />
    [State(IsDiscrete = true)]
    public partial bool? IsOn { get; internal set; }

    /// <inheritdoc />
    [State]
    public partial decimal? Brightness { get; internal set; }

    /// <inheritdoc />
    [Derived]
    public string? Title => FormatTitle("Dimmer", Endpoint);

    /// <inheritdoc />
    [Derived]
    public string IconName => "Lightbulb";

    /// <inheritdoc />
    [Derived]
    public string? IconColor => IsOn == true ? "Warning" : null;

    /// <summary>Turns the dimmer on at its last level.</summary>
    /// <inheritdoc cref="ZWaveSwitch.TurnOnAsync" path="/exception"/>
    [Operation(Title = "Turn On", Icon = "PowerSettingsNew", Position = 1)]
    public Task TurnOnAsync(CancellationToken cancellationToken) => SetLevelAsync(ZWaveValueConversion.LastLevel, cancellationToken);

    /// <inheritdoc />
    /// <inheritdoc cref="ZWaveSwitch.TurnOnAsync" path="/exception"/>
    [Operation(Title = "Turn Off", Icon = "PowerOff", Position = 2)]
    public Task TurnOffAsync(CancellationToken cancellationToken) => SetLevelAsync(0, cancellationToken);

    /// <summary>Sets the brightness; 0 turns the dimmer off, and any brightness above 0 is at least level 1.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The brightness is outside 0 to 1.</exception>
    /// <inheritdoc cref="ZWaveSwitch.TurnOnAsync" path="/exception"/>
    [Operation(Title = "Set Brightness", Icon = "BrightnessMedium", Position = 3)]
    public Task SetBrightnessAsync([OperationParameter(Unit = StateUnit.Percent)] decimal brightness, CancellationToken cancellationToken) =>
        SetLevelAsync(ZWaveValueConversion.BrightnessToLevel(brightness), cancellationToken);

    internal void Apply(byte? level, DateTimeOffset timestamp)
    {
        Brightness = level is { } brightnessLevel ? ZWaveValueConversion.LevelToBrightness(brightnessLevel) : null;
        IsOn = level is { } onLevel ? onLevel > 0 : null;
        LastUpdated = timestamp;
    }

    private Task SetLevelAsync(byte level, CancellationToken cancellationToken) => Source == ZWaveCommandClassId.Basic
        ? Device.SetBasicLevelAsync(Key.Endpoint, level, cancellationToken)
        : Device.SetMultilevelSwitchLevelAsync(Key.Endpoint, level, cancellationToken);
}
