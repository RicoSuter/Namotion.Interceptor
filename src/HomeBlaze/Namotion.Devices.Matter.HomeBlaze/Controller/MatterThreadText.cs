using MudBlazor;
using Namotion.Devices.Matter.ThreadNetwork;

namespace Namotion.Devices.Matter.HomeBlaze.Controller;

/// <summary>Describes the state of the Thread border router in words and as a color.</summary>
internal static class MatterThreadText
{
    /// <summary>Gets the state in plain words; the border router is checked only while the Matter server is connected.</summary>
    public static string GetState(MatterController controller)
        => controller.IsConnected ? GetState(controller.ThreadState, controller.ThreadNetworkName, controller.ThreadProblem) : "unknown";

    /// <summary>
    /// Gets the color of the state: neutral while the Matter server is not connected, as the state is then unknown, also
    /// when the last check's state is kept.
    /// </summary>
    public static Color GetColor(MatterController controller)
        => GetColor(controller.IsConnected, controller.ThreadState, controller.ThreadProblem);

    internal static Color GetColor(bool isMatterServerConnected, ThreadBorderRouterState? state, string? problem) => state switch
    {
        _ when !isMatterServerConnected => Color.Default,
        _ when problem is not null => Color.Warning,
        _ when IsConnected(state) => Color.Success,
        _ => Color.Default
    };

    /// <summary>Gets whether the border router is connected to its Thread network.</summary>
    public static bool IsConnected(ThreadBorderRouterState? state)
        => state is ThreadBorderRouterState.Leader or ThreadBorderRouterState.Router or ThreadBorderRouterState.Child;

    /// <summary>Gets the state in plain words; without a state, a problem means that the border router cannot be used.</summary>
    internal static string GetState(ThreadBorderRouterState? state, string? networkName, string? problem)
        => IsConnected(state) ? "connected" : GetThreadState(state, networkName) ?? GetBorderRouterState(true, state, problem);

    /// <summary>Gets whether the border router answers, in plain words; it is checked only while the Matter server is connected.</summary>
    public static string GetBorderRouterState(MatterController controller)
        => GetBorderRouterState(controller.IsConnected, controller.ThreadState, controller.ThreadProblem);

    internal static string GetBorderRouterState(bool isMatterServerConnected, ThreadBorderRouterState? state, string? problem) => state switch
    {
        _ when !isMatterServerConnected => "unknown",
        not null => "connected",
        _ => problem is null ? "checking" : "not available"
    };

    /// <summary>Gets the state of the border router's Thread network in plain words, or null while it is not known.</summary>
    public static string? GetThreadState(MatterController controller)
        => controller.IsConnected ? GetThreadState(controller.ThreadState, controller.ThreadNetworkName) : null;

    internal static string? GetThreadState(ThreadBorderRouterState? state, string? networkName) => state switch
    {
        ThreadBorderRouterState.Leader => "on (leader)",
        ThreadBorderRouterState.Router => "on (router)",
        ThreadBorderRouterState.Child => "on (child)",
        ThreadBorderRouterState.Detached => "connecting",
        ThreadBorderRouterState.Disabled => networkName is null ? "no network" : "off",
        _ => null
    };
}
