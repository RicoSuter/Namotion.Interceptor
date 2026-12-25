using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Devices;
using Namotion.Devices.Matter.Clusters;
using Namotion.Interceptor.Attributes;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter.Devices;

/// <summary>An On/Off Plug-in Unit.</summary>
[InterceptorSubject]
public partial class MatterPlug : MatterDevice, ISwitchDevice
{
    internal MatterPlug(MatterNode node, MatterDevice? parent, ushort endpoint, IReadOnlyList<uint> deviceTypes)
        : base(node, parent, endpoint, deviceTypes)
    {
    }

    [Derived]
    public bool? IsOn => GetCluster<OnOffCluster>(OnOff.Id)?.OnOff;

    [Derived]
    public override string? IconName => "Power";

    [Derived]
    public override string? IconColor => IsOn == true ? "Success" : null;

    /// <summary>Turns the plug on.</summary>
    /// <exception cref="InvalidOperationException">The device is not connected, or the controller is not connected or its connection ended.</exception>
    /// <exception cref="NotSupportedException">The endpoint has no On/Off cluster.</exception>
    [Operation(Title = "Turn on")]
    public Task TurnOnAsync(CancellationToken cancellationToken) => RequireCluster<OnOffCluster>(OnOff.Id).OnAsync(cancellationToken);

    /// <summary>Turns the plug off.</summary>
    /// <exception cref="InvalidOperationException">The device is not connected, or the controller is not connected or its connection ended.</exception>
    /// <exception cref="NotSupportedException">The endpoint has no On/Off cluster.</exception>
    [Operation(Title = "Turn off")]
    public Task TurnOffAsync(CancellationToken cancellationToken) => RequireCluster<OnOffCluster>(OnOff.Id).OffAsync(cancellationToken);

    /// <summary>Turns the plug on when it is off, else off.</summary>
    /// <exception cref="InvalidOperationException">The device is not connected, or the controller is not connected or its connection ended.</exception>
    /// <exception cref="NotSupportedException">The endpoint has no On/Off cluster.</exception>
    [Operation(Title = "Toggle")]
    public Task ToggleAsync(CancellationToken cancellationToken) => RequireCluster<OnOffCluster>(OnOff.Id).ToggleAsync(cancellationToken);
}
