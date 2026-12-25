using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Devices.Light;
using Namotion.Devices.Matter.Clusters;
using Namotion.Interceptor.Attributes;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter.Devices.Lights;

/// <summary>A Dimmable Light (0x0101): an on/off light with brightness.</summary>
[InterceptorSubject]
public partial class MatterDimmableLight : MatterOnOffLight, IBrightnessState, IBrightnessController
{
    internal MatterDimmableLight(MatterNode node, MatterDevice? parent, ushort endpoint, IReadOnlyList<uint> deviceTypes)
        : base(node, parent, endpoint, deviceTypes)
    {
    }

    /// <summary>Gets the brightness from CurrentLevel, also while the light is off, when it is the level the light turns on at.</summary>
    [Derived]
    public decimal? Brightness => GetCluster<LevelControlCluster>(LevelControl.Id)?.CurrentLevel is { } level ? MatterConversions.ToBrightness(level) : null;

    /// <summary>Sets the brightness; 0 turns the light off, any other value turns it on at the level clamped to its range.</summary>
    /// <exception cref="InvalidOperationException">The device is not connected, or the controller is not connected or its connection ended.</exception>
    /// <exception cref="NotSupportedException">The endpoint has no Level Control cluster, or for 0, no On/Off cluster.</exception>
    [Operation(Title = "Set brightness")]
    public Task SetBrightnessAsync(decimal brightness, CancellationToken cancellationToken)
    {
        if (brightness <= 0)
        {
            return TurnOffAsync(cancellationToken);
        }

        var levelControl = RequireCluster<LevelControlCluster>(LevelControl.Id);
        var level = MatterConversions.ToLevel(brightness, levelControl.MinLevel, levelControl.MaxLevel);
        return levelControl.MoveToLevelWithOnOffAsync(level, null, default, default, cancellationToken);
    }
}
