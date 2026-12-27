using Microsoft.Extensions.Hosting;

namespace Namotion.Interceptor.Hosting.Handler;

internal sealed class HostedServiceAttachment<T> : IHostedServiceAttachment<T>, IHostedServiceSlotAccess
    where T : class, IHostedService
{
    public HostedServiceAttachment(HostedServiceSlot slot)
    {
        Slot = slot;
    }

    public HostedServiceSlot Slot { get; }

    public T? Current => (T?)Slot.Current;

    public Exception? Fault => Slot.Fault;

    public HostedServiceAttachmentState GetState(out T? current)
    {
        var state = Slot.GetState(out var instance);
        current = (T?)instance;
        return state;
    }

    IHostedService? IHostedServiceAttachment.Current => Slot.Current;

    HostedServiceAttachmentState IHostedServiceAttachment.GetState(out IHostedService? current)
        => Slot.GetState(out current);
}
