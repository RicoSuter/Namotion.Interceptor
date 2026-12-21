using Namotion.Interceptor.Hosting.Handler;
using Namotion.Interceptor.Hosting.Tests.Models;

namespace Namotion.Interceptor.Hosting.Tests;

/// <summary>
/// Arms one <see cref="TestHook"/> per seam the hosting code carries. Named per seam rather than taking
/// the property, so a call site says which interleaving it drives and cannot arm an awaitable seam with
/// a blocking body.
/// </summary>
internal static class TestHookExtensions
{
    /// <summary>Holds the drain after it began and before it clears liveness.</summary>
    public static TestHook HoldAtDrain(this HostedServiceHandler handler)
        => TestHook.Arm(hook => handler.DrainTestHook = hook);

    /// <summary>Holds the drain between its snapshot and the stops it enqueues.</summary>
    public static TestHook HoldAtDrainEnqueue(this HostedServiceHandler handler)
        => TestHook.Arm(hook => handler.DrainEnqueueTestHook = hook);

    /// <summary>Holds the drain between its first wait for in flight transitions and the release loop.</summary>
    public static TestHook HoldAtDrainRelease(this HostedServiceHandler handler)
        => TestHook.Arm(hook => handler.DrainReleaseTestHook = hook);

    /// <summary>Holds an attach between its ownership take and the gate re-read after it.</summary>
    public static TestHook HoldAtOwnershipTake(this HostedServiceHandler handler)
        => TestHook.ArmBlocking(hook => handler.OwnershipTakenTestHook = hook);

    /// <summary>Holds a liveness write inside the graph mutation lock it is taken under.</summary>
    public static TestHook HoldAtLivenessWrite(this HostedServiceHandler handler)
        => TestHook.ArmBlocking(hook => handler.LivenessWriteTestHook = hook);

    /// <summary>Holds every transition on the slot's queue at the top of its body.</summary>
    public static TestHook HoldAtTransition(this HostedServiceSlot slot)
        => TestHook.Arm(hook => slot.TransitionTestHook = hook);

    /// <summary>Holds a take inside the queue lock, between the take and the enqueue.</summary>
    public static TestHook HoldAtQueueLock(this HostedServiceSlot slot)
        => TestHook.ArmBlocking(hook => slot.QueueLockTestHook = hook);

    /// <summary>Holds the subject inside its own <c>StopAsync</c>.</summary>
    public static TestHook HoldAtStop(this CountingHostedSubject subject)
        => TestHook.Arm(hook => subject.StopHold = hook);

    /// <summary>Holds a factory attachment's instance inside its own <c>StopAsync</c>.</summary>
    public static TestHook HoldAtStop(this TrackedBackgroundService instance)
        => TestHook.Arm(hook => instance.StopHold = hook);
}
