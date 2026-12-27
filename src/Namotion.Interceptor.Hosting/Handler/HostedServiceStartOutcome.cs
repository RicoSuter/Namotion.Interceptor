namespace Namotion.Interceptor.Hosting.Handler;

/// <summary>
/// The outcome of one start, for an awaited attach: whether the shutdown kept it from running. Per start rather than per
/// slot, so a later start on the same slot cannot overwrite it before the attach reads it.
/// </summary>
internal sealed class HostedServiceStartOutcome
{
    private bool _refusedByShutdown;

    /// <summary>Whether the start returned without starting because the shutdown had begun. Read after the start completed.</summary>
    public bool RefusedByShutdown => Volatile.Read(ref _refusedByShutdown);

    /// <summary>Records that the shutdown kept the start from running. Only the start body calls it.</summary>
    public void MarkRefusedByShutdown() => Volatile.Write(ref _refusedByShutdown, true);
}
