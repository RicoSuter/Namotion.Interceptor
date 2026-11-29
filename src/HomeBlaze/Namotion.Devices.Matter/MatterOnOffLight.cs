using HomeBlaze.Abstractions.Devices.Light;
using Namotion.Devices.Matter.Clusters;
using Namotion.Interceptor.Attributes;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter;

/// <summary>
/// An On/Off Light (0x0100), and the base of the lights that can do more. A capability whose cluster the light lacks
/// reads null, and its method throws <see cref="NotSupportedException"/>.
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

    public Task TurnOnAsync(CancellationToken cancellationToken) => RequireCluster<OnOffCluster>(OnOff.Id).OnAsync(cancellationToken);

    public Task TurnOffAsync(CancellationToken cancellationToken) => RequireCluster<OnOffCluster>(OnOff.Id).OffAsync(cancellationToken);
}
