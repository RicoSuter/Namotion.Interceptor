namespace Namotion.Interceptor.Hosting.Handler;

internal static class HostedServiceAttachmentExtensions
{
    public static HostedServiceSlot GetSlot(this IHostedServiceAttachment attachment)
        => ((IHostedServiceSlotAccess)attachment).Slot;
}
