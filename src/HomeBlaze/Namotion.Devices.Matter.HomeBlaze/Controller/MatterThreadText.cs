namespace Namotion.Devices.Matter.HomeBlaze.Controller;

/// <summary>Describes the state of the Thread border router.</summary>
internal static class MatterThreadText
{
    /// <summary>Gets the state in plain words.</summary>
    public static string GetState(MatterController controller) => GetState(controller.ThreadState, controller.ThreadNetworkName, controller.ThreadProblem);

    /// <summary>Gets whether the border router is connected to its Thread network.</summary>
    public static bool IsConnected(ThreadBorderRouterState? state)
        => state is ThreadBorderRouterState.Leader or ThreadBorderRouterState.Router or ThreadBorderRouterState.Child;

    /// <summary>Gets the state in plain words; without a state, a problem means that the border router cannot be used.</summary>
    internal static string GetState(ThreadBorderRouterState? state, string? networkName, string? problem) => state switch
    {
        _ when IsConnected(state) => "connected",
        ThreadBorderRouterState.Detached => "connecting",
        ThreadBorderRouterState.Disabled => networkName is null ? "no network" : "off",
        _ => problem is null ? "checking" : "not available"
    };
}
