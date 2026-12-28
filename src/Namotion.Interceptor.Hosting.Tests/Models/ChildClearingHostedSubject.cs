using Microsoft.Extensions.Hosting;
using Namotion.Interceptor.Attributes;

namespace Namotion.Interceptor.Hosting.Tests.Models;

/// <summary>A hosted subject whose own stop takes its child out of the graph.</summary>
[InterceptorSubject]
public partial class ChildClearingHostedSubject : IHostedService
{
    public partial PersonWithLifecycleService? Child { get; set; }

    /// <summary>Awaited inside <see cref="StopAsync"/> before the child is cleared, without honoring its token.</summary>
    public Task? StopHold { get; set; }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (StopHold is not null)
        {
            await StopHold;
        }

        Child = null;
    }
}
