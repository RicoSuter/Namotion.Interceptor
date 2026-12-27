namespace Namotion.Interceptor.Hosting.Handler;

/// <summary>Lets the handler reach the slot from a non generic attachment.</summary>
internal interface IHostedServiceSlotAccess
{
    HostedServiceSlot Slot { get; }
}
