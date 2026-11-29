using HomeBlaze.Abstractions.Devices;
using Namotion.Devices.Matter.Clusters;
using Namotion.Interceptor.Attributes;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter;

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

    public Task TurnOnAsync(CancellationToken cancellationToken) => RequireCluster<OnOffCluster>(OnOff.Id).OnAsync(cancellationToken);

    public Task TurnOffAsync(CancellationToken cancellationToken) => RequireCluster<OnOffCluster>(OnOff.Id).OffAsync(cancellationToken);
}
