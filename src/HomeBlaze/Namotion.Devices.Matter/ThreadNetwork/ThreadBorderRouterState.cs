namespace Namotion.Devices.Matter.ThreadNetwork;

/// <summary>The state of a Thread border router in its network.</summary>
public enum ThreadBorderRouterState
{
    /// <summary>Thread is turned off.</summary>
    Disabled,

    /// <summary>The border router is looking for its network or starting it.</summary>
    Detached,

    /// <summary>The border router is connected through another router.</summary>
    Child,

    /// <summary>The border router is a router of the network.</summary>
    Router,

    /// <summary>The border router is the router that leads the network, as it is when it is the only one.</summary>
    Leader
}
