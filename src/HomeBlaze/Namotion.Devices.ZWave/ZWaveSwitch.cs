using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Devices;
using Namotion.Devices.ZWave.Mapping;
using Namotion.Interceptor.Attributes;
using Namotion.ZWave;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave;

/// <summary>An on/off switch of an endpoint: Binary Switch, or Basic on a binary switch device.</summary>
[InterceptorSubject]
public partial class ZWaveSwitch : ZWaveComponent, IPowerRelay, ITitleProvider, IIconProvider
{
    internal ZWaveSwitch(ZWaveDevice device, ZWaveComponentKey key, ZWaveCommandClassId source)
        : base(device, key, source)
    {
        IsOn = null;
    }

    /// <inheritdoc />
    [State(IsDiscrete = true)]
    public partial bool? IsOn { get; internal set; }

    /// <inheritdoc />
    [Derived]
    public string? Title => FormatTitle("Switch", Endpoint);

    /// <inheritdoc />
    [Derived]
    public string IconName => IsOn == true ? "ToggleOn" : "ToggleOff";

    /// <inheritdoc />
    [Derived]
    public string? IconColor => IsOn == true ? "Success" : null;

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The device is no longer part of the hub, the stick is not connected, the node is presumed dead, or the endpoint is not available, as a reinterview set it aside or the node no longer has it.</exception>
    /// <exception cref="ObjectDisposedException">The hub closed the connection while the request ran, as it reconnected or stopped.</exception>
    /// <exception cref="TimeoutException">A sleeping node did not wake up within <see cref="ZWaveDevice.WakeUpTimeout"/>.</exception>
    /// <exception cref="ZWaveException">The request failed in the SDK: <see cref="ZWaveConnectionException"/>, <see cref="ZWaveTransmitException"/> or <see cref="ZWaveTimeoutException"/>.</exception>
    [Operation(Title = "Turn On", Icon = "PowerSettingsNew", Position = 1)]
    public Task TurnOnAsync(CancellationToken cancellationToken) => SetAsync(true, cancellationToken);

    /// <inheritdoc />
    /// <inheritdoc cref="ZWaveSwitch.TurnOnAsync" path="/exception"/>
    [Operation(Title = "Turn Off", Icon = "PowerOff", Position = 2)]
    public Task TurnOffAsync(CancellationToken cancellationToken) => SetAsync(false, cancellationToken);

    internal void Apply(bool? isOn, DateTimeOffset timestamp)
    {
        IsOn = isOn;
        LastUpdated = timestamp;
    }

    private Task SetAsync(bool isOn, CancellationToken cancellationToken)
    {
        if (Source == ZWaveCommandClassId.Basic)
        {
            return Device.SetBasicLevelAsync(Key.Endpoint, isOn ? ZWaveValueConversion.LastLevel : (byte)0, cancellationToken);
        }

        return Device.SendAsync(Key.Endpoint,
            (endpoint, token) => endpoint.SwitchBinary.SetAsync(isOn, token),
            static (endpoint, token) => endpoint.SwitchBinary.GetAsync(token),
            cancellationToken);
    }
}
