namespace Namotion.Devices.Matter.HomeBlaze;

/// <summary>Describes the state of the Thread border router.</summary>
internal static class MatterThreadText
{
    /// <summary>Gets the state in plain words.</summary>
    public static string GetState(MatterController controller) => GetState(controller.ThreadState, controller.ThreadNetworkName, controller.ThreadProblem);

    /// <summary>Gets the state in plain words; without a state, a problem means that the border router cannot be used.</summary>
    internal static string GetState(ThreadBorderRouterState? state, string? networkName, string? problem) => state switch
    {
        ThreadBorderRouterState.Leader or ThreadBorderRouterState.Router or ThreadBorderRouterState.Child => "connected",
        ThreadBorderRouterState.Detached => "connecting",
        ThreadBorderRouterState.Disabled => networkName is null ? "no network" : "off",
        _ => problem is null ? "checking" : "not available"
    };
}
