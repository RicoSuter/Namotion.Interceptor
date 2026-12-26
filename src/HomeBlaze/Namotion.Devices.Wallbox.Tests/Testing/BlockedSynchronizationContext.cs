namespace Namotion.Devices.Wallbox.Tests.Testing;

/// <summary>
/// Never runs its callbacks, like the context of a UI whose thread is blocked.
/// </summary>
internal sealed class BlockedSynchronizationContext : SynchronizationContext
{
    public override void Post(SendOrPostCallback d, object? state)
    {
        // Blocked.
    }
}
