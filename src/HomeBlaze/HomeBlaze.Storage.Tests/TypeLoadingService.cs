using HomeBlaze.Abstractions;
using HomeBlaze.Samples;
using HomeBlaze.Services;
using Microsoft.Extensions.Hosting;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Storage.Tests;

/// <summary>
/// Stands in for a plugin provider: defers startup from its start until it added its types.
/// </summary>
[InterceptorSubject]
public partial class TypeLoadingService : BackgroundService, IConfigurable
{
    private readonly TypeProvider _typeProvider;

    public TypeLoadingService(TypeProvider typeProvider)
    {
        _typeProvider = typeProvider;
    }

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        var startupDeferral = ((IInterceptorSubject)this).Context.DeferStartupCompletion();
        await base.StartAsync(cancellationToken);
        StartupGate.ReleaseWhenCompleted(startupDeferral, ExecuteTask!);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Lets the nested storage's scan run concurrently, as a download would.
        await Task.Yield();
        _typeProvider.AddAssembly(typeof(Motor).Assembly);
    }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
