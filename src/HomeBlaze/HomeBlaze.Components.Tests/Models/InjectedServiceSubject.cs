using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Microsoft.Extensions.Hosting;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Components.Tests.Models;

/// <summary>
/// A hosted subject whose constructor takes a service, so no context constructor is generated and it is created detached.
/// </summary>
[InterceptorSubject]
public partial class InjectedServiceSubject : IConfigurable, IHostedService
{
    public InjectedServiceSubject(TimeProvider timeProvider)
    {
        TimeProvider = timeProvider;
        Interval = 5;
        Password = string.Empty;
        Reading = string.Empty;
    }

    public TimeProvider TimeProvider { get; }

    public int StartCount { get; private set; }

    [Configuration]
    [State("Poll interval", Position = 1)]
    public partial int Interval { get; set; }

    [Configuration(IsSecret = true)]
    public partial string Password { get; set; }

    [State]
    public partial string Reading { get; set; }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        StartCount++;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
