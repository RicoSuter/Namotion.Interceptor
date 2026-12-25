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

    [Operation(Title = "Turn on")]
    public Task TurnOnAsync(CancellationToken cancellationToken) => RequireCluster<OnOffCluster>(OnOff.Id).OnAsync(cancellationToken);

    [Operation(Title = "Turn off")]
    public Task TurnOffAsync(CancellationToken cancellationToken) => RequireCluster<OnOffCluster>(OnOff.Id).OffAsync(cancellationToken);

    [Operation(Title = "Toggle")]
    public Task ToggleAsync(CancellationToken cancellationToken) => RequireCluster<OnOffCluster>(OnOff.Id).ToggleAsync(cancellationToken);
}
