using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Devices.Light;
using Namotion.Devices.Matter.Clusters;
using Namotion.Interceptor.Attributes;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter.Devices.Lights;

/// <summary>
/// An On/Off Light (0x0100), and the base of the lights that can do more. A capability whose cluster the light lacks
/// reads null, and its method throws <see cref="NotSupportedException"/>; while the light is not connected, every
/// method throws <see cref="InvalidOperationException"/>.
/// </summary>
[InterceptorSubject]
public partial class MatterOnOffLight : MatterDevice, ILightbulb
{
    internal MatterOnOffLight(MatterNode node, MatterDevice? parent, ushort endpoint, IReadOnlyList<uint> deviceTypes)
        : base(node, parent, endpoint, deviceTypes)
    {
    }

    [Derived]
    public bool? IsOn => GetCluster<OnOffCluster>(OnOff.Id)?.OnOff;

    [Derived]
    public decimal? Lumen => null;

    [Derived]
    public override string? IconName => "Lightbulb";

    [Derived]
    public override string? IconColor => (IsConnected, IsOn) switch
    {
        (false, _) => "Error",
        (_, true) => "Warning",
        _ => "Default"
    };

    /// <summary>Turns the light on.</summary>
    /// <exception cref="InvalidOperationException">The device is not connected, or the controller is not connected or its connection ended.</exception>
    /// <exception cref="NotSupportedException">The endpoint has no On/Off cluster.</exception>
    [Operation(Title = "Turn on")]
    public Task TurnOnAsync(CancellationToken cancellationToken) => RequireCluster<OnOffCluster>(OnOff.Id).OnAsync(cancellationToken);

    /// <summary>Turns the light off.</summary>
    /// <exception cref="InvalidOperationException">The device is not connected, or the controller is not connected or its connection ended.</exception>
    /// <exception cref="NotSupportedException">The endpoint has no On/Off cluster.</exception>
    [Operation(Title = "Turn off")]
    public Task TurnOffAsync(CancellationToken cancellationToken) => RequireCluster<OnOffCluster>(OnOff.Id).OffAsync(cancellationToken);

    /// <summary>Turns the light on when it is off, else off.</summary>
    /// <exception cref="InvalidOperationException">The device is not connected, or the controller is not connected or its connection ended.</exception>
    /// <exception cref="NotSupportedException">The endpoint has no On/Off cluster.</exception>
    [Operation(Title = "Toggle")]
    public Task ToggleAsync(CancellationToken cancellationToken) => RequireCluster<OnOffCluster>(OnOff.Id).ToggleAsync(cancellationToken);
}
